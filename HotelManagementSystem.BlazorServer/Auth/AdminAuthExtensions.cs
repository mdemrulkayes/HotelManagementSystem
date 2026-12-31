#nullable enable
using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Business.Accounts;
using Business.Shared;
using HotelManagementSystem.Hosting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace HotelManagementSystem.BlazorServer.Auth;

/// <summary>OpenID Connect sign-in of the admin site: code flow with PKCE, cookie, server-side tokens.</summary>
public static class AdminAuthExtensions
{
    public static IServiceCollection AddHmsAdminAuthentication(this IServiceCollection services,
        IConfiguration configuration, IHostEnvironment environment)
    {
        var keys = services.AddHmsSignInSettings(configuration, environment, requireAdminSecret: true);

        services.AddSingleton<ITicketStore, MemoryTicketStore>();
        services.AddSingleton<SessionRefresher>();
        services.AddCascadingAuthenticationState();
        services.AddScoped<AuthenticationStateProvider, SessionAuthenticationStateProvider>();
        services.AddAuthorization();

        var authentication = services.AddAuthentication(AdminSession.CookieScheme)
            .AddCookie(AdminSession.CookieScheme, options =>
            {
                options.Cookie.Name = AdminSession.Cookie;
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.LoginPath = AdminSession.LoginPath;
                options.ReturnUrlParameter = "returnUrl";
                options.AccessDeniedPath = "/unauthorize";
                // The longest session of the realm. Not sliding: the handler would write back an older ticket.
                options.ExpireTimeSpan = TimeSpan.FromHours(10);
                options.SlidingExpiration = false;
                options.Events.OnValidatePrincipal = ValidateAsync;
            });
        services.AddOptions<CookieAuthenticationOptions>(AdminSession.CookieScheme)
            .Configure<ITicketStore>((options, store) => options.SessionStore = store);

        foreach (var key in keys)
        {
            authentication.AddOpenIdConnect(AdminSession.SchemeFor(key), _ => { });
            services.AddOptions<OpenIdConnectOptions>(AdminSession.SchemeFor(key))
                .Configure<IOptions<SignInSettings>>((options, settings) =>
                    Configure(options, key, settings.Value.Providers[key], environment.IsDevelopment()));
        }

        return services;
    }

    public static IEndpointRouteBuilder MapHmsAdminAuthentication(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(AdminSession.SignInPath, SignInAsync).AllowAnonymous();
        endpoints.MapPost(AdminSession.SignOutPath, SignOutAsync).AllowAnonymous();
        return endpoints;
    }

    private static void Configure(OpenIdConnectOptions options, string key, ProviderSettings provider,
        bool development)
    {
        options.SignInScheme = AdminSession.CookieScheme;
        options.Authority = provider.Authority;
        options.MetadataAddress = provider.EffectiveMetadataAddress;
        options.RequireHttpsMetadata = !development;
        options.ClientId = provider.AdminClientId;
        options.ClientSecret = provider.AdminClientSecret;
        options.ResponseType = OpenIdConnectResponseType.Code;
        // Form posts would need secure cookies, and local development is plain HTTP.
        options.ResponseMode = OpenIdConnectResponseMode.Query;
        options.UsePkce = true;
        options.SaveTokens = true;
        options.MapInboundClaims = false;
        options.GetClaimsFromUserInfoEndpoint = false;
        options.BackchannelTimeout = TimeSpan.FromSeconds(10);
        options.TokenValidationParameters.ValidIssuer = provider.Authority;
        options.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(30);

        options.Scope.Clear();
        foreach (var scope in provider.EffectiveAdminScopes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            options.Scope.Add(scope);

        options.CallbackPath = "/signin-oidc/" + key;
        options.SignedOutCallbackPath = "/signout-callback/" + key;
        options.RemoteSignOutPath = "/signout-oidc/" + key;
        options.SignedOutRedirectUri = AdminSession.LoginPath;

        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.NonceCookie.SameSite = SameSiteMode.Lax;
        options.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;

        options.Events = new OpenIdConnectEvents
        {
            OnTokenValidated = async context =>
            {
                try
                {
                    context.Principal = await context.HttpContext.RequestServices.WithAccountAsync(key,
                        context.Principal!, context.HttpContext.RequestAborted);
                }
                catch (AppException exception)
                {
                    context.Fail(exception.Message);
                }
            },
            OnTicketReceived = context => SignInSession.EndOtherPersonsAsync(context.HttpContext, context.Principal),
            // A forged or stale return, a refused code, or a provider that stopped answering.
            OnRemoteFailure = context =>
            {
                Log(context.HttpContext).LogWarning("Sign-in through {Provider} failed: {Reason}", key,
                    context.Failure?.GetType().Name);
                context.Response.Redirect(AdminSession.LoginPath + "?error=failed");
                context.HandleResponse();
                return Task.CompletedTask;
            },
        };
    }

    private static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var key = context.Principal?.FindFirst(AdminSession.SessionClaim)?.Value;
        var check = key is null
            ? new SessionCheck(SessionStatus.Ended)
            : await context.HttpContext.RequestServices.GetRequiredService<SessionRefresher>()
                .EnsureFreshAsync(key, context.HttpContext.RequestAborted);

        if (check.Status == SessionStatus.Valid && check.Principal is not null)
        {
            context.ReplacePrincipal(check.Principal);
            return;
        }

        context.RejectPrincipal();
        // Unavailable keeps the cookie, so that a later request can try again.
        if (check.Status == SessionStatus.Ended)
            await context.HttpContext.SignOutAsync(AdminSession.CookieScheme);
    }

    private static async Task<IResult> SignInAsync(HttpContext context, IOptions<SignInSettings> settings,
        string? provider, string? returnUrl)
    {
        if (provider is null || !settings.Value.Providers.ContainsKey(provider))
            return Results.NotFound();

        try
        {
            await context.ChallengeAsync(AdminSession.SchemeFor(provider),
                new AuthenticationProperties { RedirectUri = AdminSession.LocalPath(returnUrl) });
            return Results.Empty;
        }
        catch (Exception exception) when (!context.RequestAborted.IsCancellationRequested)
        {
            Log(context).LogWarning(exception, "The sign-in provider {Provider} is unreachable", provider);
            return Results.LocalRedirect(AdminSession.LoginPath + "?error=unavailable");
        }
    }

    private static async Task<IResult> SignOutAsync(HttpContext context, IAntiforgery antiforgery,
        IOptions<SignInSettings> settings)
    {
        if (!await antiforgery.IsRequestValidAsync(context))
            return Results.BadRequest();

        var provider = context.User.FindFirst(AccountClaims.Provider)?.Value;
        var redirected = false;
        if (provider is not null && settings.Value.Providers.ContainsKey(provider))
        {
            try
            {
                // Before the cookie goes: the provider wants the identity token of the session.
                await context.SignOutAsync(AdminSession.SchemeFor(provider));
                redirected = true;
            }
            catch (Exception exception) when (!context.RequestAborted.IsCancellationRequested)
            {
                Log(context).LogWarning(exception, "Sign-out at {Provider} failed; the app session ends anyway",
                    provider);
            }
        }

        await context.SignOutAsync(AdminSession.CookieScheme);
        return redirected ? Results.Empty : Results.LocalRedirect(AdminSession.LoginPath);
    }

    private static ILogger Log(HttpContext context) =>
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AdminAuthExtensions));
}
