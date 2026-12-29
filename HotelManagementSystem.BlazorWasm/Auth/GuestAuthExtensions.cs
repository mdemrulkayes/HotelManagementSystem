using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Common.Contracts.Accounts;
using HotelManagementSystem.BlazorWasm.Service;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace HotelManagementSystem.BlazorWasm.Auth;

/// <summary>Sign-in of the guest site: code flow with PKCE, set up from what the API says (architecture 4.1, 4.7).</summary>
public static class GuestAuthExtensions
{
    public static async Task AddHmsGuestAuthenticationAsync(this WebAssemblyHostBuilder builder, ApiSettings api)
    {
        var config = await ReadConfigAsync(api);
        var current = await ChooseAsync(builder.Services, config);
        builder.Services.AddHmsGuestAuthentication(api, new GuestSignInConfig(config, current));
    }

    public static IServiceCollection AddHmsGuestAuthentication(this IServiceCollection services, ApiSettings api,
        GuestSignInConfig setup)
    {
        services.AddSingleton(setup);
        services.AddSingleton<SessionMonitor>();
        services.AddScoped<SignInService>();
        services.AddCascadingAuthenticationState();

        if (setup.Current is { } provider)
        {
            services.AddOidcAuthentication(options =>
            {
                options.ProviderOptions.Authority = provider.Authority;
                options.ProviderOptions.ClientId = provider.ClientId;
                options.ProviderOptions.ResponseType = "code";
                options.ProviderOptions.DefaultScopes.Clear();
                foreach (var scope in provider.Scopes)
                    options.ProviderOptions.DefaultScopes.Add(scope);
                options.UserOptions.NameClaim = "name";
            });
            // The last registration wins: the library's own service, with a failed return reported as one.
            services.AddScoped<IRemoteAuthenticationService<RemoteAuthenticationState>>(scope => new SignInCallback(
                (IRemoteAuthenticationService<RemoteAuthenticationState>)scope
                    .GetRequiredService<AuthenticationStateProvider>()));
        }
        else
        {
            services.AddAuthorizationCore();
            services.AddScoped<AuthenticationStateProvider, AnonymousAuthenticationStateProvider>();
        }

        services.AddScoped(provider => new HttpClient(new ApiTokenHandler(api,
            provider.GetRequiredService<AuthenticationStateProvider>(),
            provider.GetRequiredService<SessionMonitor>(),
            provider.GetService<IAccessTokenProvider>())
        {
            InnerHandler = new HttpClientHandler(),
        })
        {
            BaseAddress = api.BaseAddress,
            Timeout = TimeSpan.FromSeconds(30),
        });

        return services;
    }

    // Null when the API cannot be reached or answers nonsense; the site then only browses, and says so on its pages.
    private static async Task<PublicConfig?> ReadConfigAsync(ApiSettings api)
    {
        if (api.BaseAddress is null)
            return null;

        using var client = new HttpClient { BaseAddress = api.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
        try
        {
            return await client.GetFromJsonAsync<PublicConfig>("config");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException
            or NotSupportedException)
        {
            return null;
        }
    }

    // The provider chosen earlier in this tab, otherwise the first one.
    private static async Task<AuthProviderInfo?> ChooseAsync(IServiceCollection services, PublicConfig? config)
    {
        if (config is null || config.Providers.Count == 0)
            return null;

        await using var early = services.BuildServiceProvider();
        string? stored = null;
        try
        {
            stored = await early.GetRequiredService<IJSRuntime>()
                .InvokeAsync<string?>("sessionStorage.getItem", SignInService.StorageKey);
        }
        catch (JSException)
        {
            // Storage is blocked: the first provider.
        }

        return config.Providers.FirstOrDefault(p => p.Key == stored) ?? config.Providers[0];
    }

    private sealed class AnonymousAuthenticationStateProvider : AuthenticationStateProvider
    {
        private static readonly Task<AuthenticationState> Anonymous =
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));

        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Anonymous;
    }
}
