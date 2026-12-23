using System.Net;
using System.Security.Claims;
using Bunit;
using Common.Contracts.Accounts;
using HotelManagementSystem.BlazorWasm.Auth;
using HotelManagementSystem.BlazorWasm.Service;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Extensions.DependencyInjection;

namespace HotelManagementSystem.UnitTests.Auth;

public sealed class GuestSignInTests : BunitContext
{
    private static readonly ApiSettings Api = new(new Uri("http://api.example.test/api/"));

    private readonly Recorder _sent = new();
    private readonly State _state = new();
    private readonly Tokens _tokens = new();
    private readonly SessionMonitor _session = new();

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    private HttpClient Client() => new(new ApiTokenHandler(Api, _state, _session, _tokens) { InnerHandler = _sent });

    [Fact]
    public async Task A_signed_in_call_to_the_API_carries_the_token()
    {
        _state.SignIn();
        using var client = Client();

        await client.GetAsync("http://api.example.test/api/me", Token);

        Assert.Equal("Bearer access", _sent.Authorization);
    }

    [Theory]
    [InlineData(true, "http://elsewhere.example.test/api/me")]
    [InlineData(false, "http://api.example.test/api/hotelrooms")]
    public async Task No_token_goes_elsewhere_or_is_asked_for_without_a_sign_in(bool signedIn, string address)
    {
        if (signedIn)
            _state.SignIn();
        using var client = Client();

        await client.GetAsync(address, Token);

        Assert.Null(_sent.Authorization);
        Assert.Equal(0, _tokens.Requests);
    }

    [Fact]
    public async Task A_sign_in_after_the_first_call_is_seen()
    {
        using var client = Client();
        await client.GetAsync("http://api.example.test/api/hotelrooms", Token);

        _state.SignIn();
        await client.GetAsync("http://api.example.test/api/me", Token);

        Assert.Equal("Bearer access", _sent.Authorization);
    }

    [Fact]
    public async Task A_session_that_cannot_be_renewed_is_reported_and_the_call_still_goes_out()
    {
        _state.SignIn();
        _tokens.Available = false;
        using var client = Client();

        var response = await client.GetAsync("http://api.example.test/api/hotelrooms", Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(_sent.Authorization);
        Assert.True(_session.HasEnded);
    }

    [Fact]
    public async Task A_cancelled_call_is_not_sent()
    {
        using var client = Client();
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetAsync("http://api.example.test/api/me", cancel.Token));
    }

    private SignInService SignIn()
    {
        AuthProviderInfo Info(string key, bool registration) =>
            new(key, key, $"https://{key}.example.test", "hms-guest", ["openid"], registration);
        var first = Info("first", true);
        var config = new PublicConfig([first, Info("second", false)], PaymentsSimulated: false);
        return new SignInService(new GuestSignInConfig(config, first),
            Services.GetRequiredService<NavigationManager>(), JSInterop.JSRuntime);
    }

    [Fact]
    public async Task Registering_with_the_loaded_provider_asks_it_to_create_an_account()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var navigation = (Bunit.TestDoubles.BunitNavigationManager)Services.GetRequiredService<NavigationManager>();

        Assert.True(await SignIn().StartAsync("first", "/hotel/rooms", register: true));

        var entry = navigation.History.First();
        Assert.Equal("authentication/login", entry.Uri);
        Assert.Contains("\"prompt\":\"create\"", entry.Options.HistoryEntryState);
        Assert.Contains("/hotel/rooms", entry.Options.HistoryEntryState);
    }

    [Fact]
    public async Task Another_provider_is_stored_and_the_page_loaded_again()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var navigation = (Bunit.TestDoubles.BunitNavigationManager)Services.GetRequiredService<NavigationManager>();

        Assert.True(await SignIn().StartAsync("second", "https://elsewhere.test", register: false));

        var entry = navigation.History.First();
        Assert.Equal("sign-in/second?returnUrl=%2F", entry.Uri);
        Assert.True(entry.Options.ForceLoad);
        Assert.Equal(SignInService.StorageKey, JSInterop.Invocations["sessionStorage.setItem"].Single().Arguments[0]);
    }

    [Fact]
    public async Task An_unknown_provider_starts_nothing() =>
        Assert.False(await SignIn().StartAsync("third", null, register: false));

    [Fact]
    public async Task Without_an_API_the_site_is_set_up_for_browsing()
    {
        var services = new ServiceCollection().AddHmsGuestAuthentication(Api, new GuestSignInConfig(null, null));
        services.AddSingleton(Services.GetRequiredService<NavigationManager>());
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        // Components get a state provider and the API client, and nothing needs the sign-in library.
        Assert.NotNull(scope.ServiceProvider.GetService<AuthenticationStateProvider>());
        Assert.Null(scope.ServiceProvider.GetService<IAccessTokenProvider>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<HttpClient>().BaseAddress);
    }

    private sealed class Recorder : HttpMessageHandler
    {
        public string? Authorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Authorization = request.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private sealed class State : AuthenticationStateProvider
    {
        private ClaimsPrincipal _user = new(new ClaimsIdentity());

        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(_user));

        public void SignIn()
        {
            _user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "u")], "test"));
            NotifyAuthenticationStateChanged(Task.FromResult(new AuthenticationState(_user)));
        }
    }

    private sealed class Tokens : IAccessTokenProvider
    {
        public bool Available { get; set; } = true;

        public int Requests { get; private set; }

        public ValueTask<AccessTokenResult> RequestAccessToken()
        {
            Requests++;
            return ValueTask.FromResult(new AccessTokenResult(
                Available ? AccessTokenResultStatus.Success : AccessTokenResultStatus.RequiresRedirect,
                new AccessToken { Value = "access", Expires = DateTimeOffset.MaxValue }, "authentication/login",
                new InteractiveRequestOptions { Interaction = InteractionType.GetToken, ReturnUrl = "/" }));
        }

        public ValueTask<AccessTokenResult> RequestAccessToken(AccessTokenRequestOptions options) =>
            RequestAccessToken();
    }
}
