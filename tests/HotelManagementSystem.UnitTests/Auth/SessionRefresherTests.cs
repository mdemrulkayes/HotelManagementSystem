using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Business.Accounts;
using Common.Contracts.Accounts;
using HotelManagementSystem.BlazorServer.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.UnitTests.Auth;

public sealed class SessionRefresherTests : IDisposable
{
    private static readonly TestProvider Provider = new("test");

    private readonly SettableTime _time = new();
    private readonly TokenEndpoint _endpoint = new();
    private readonly FakeAccounts _accounts = new();
    private readonly MemoryTicketStore _tickets;
    private readonly ServiceProvider _services;
    private readonly SessionRefresher _refresher;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public SessionRefresherTests()
    {
        _tickets = new MemoryTicketStore(_time);
        _services = new ServiceCollection().AddSingleton<IAccountService>(_accounts).BuildServiceProvider();
        var options = new OpenIdConnectOptions
        {
            ClientId = "hms-admin",
            ClientSecret = "test-secret",
            ConfigurationManager = Provider.Manager,
            Backchannel = new HttpClient(_endpoint),
        };
        options.TokenValidationParameters.ValidIssuer = Provider.Authority;
        _refresher = new SessionRefresher(_tickets, new Options(options),
            _services.GetRequiredService<IServiceScopeFactory>(), _time, NullLogger<SessionRefresher>.Instance);
    }

    public void Dispose() => _services.Dispose();

    /// <summary>A stored session whose access token ends after <paramref name="left"/>.</summary>
    private async Task<string> SignedInAsync(TimeSpan left, string? refreshToken = "refresh-1")
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", "user"), new Claim(AccountClaims.Provider, "test"), new Claim(AccountClaims.Link, "Ok"),
                new Claim(AccountClaims.UserId, "account-user"), new Claim(AccountClaims.Role, AppRoles.Admin)],
            "test", AccountClaims.Name, AccountClaims.Role));
        var properties = new AuthenticationProperties { ExpiresUtc = _time.GetUtcNow().AddHours(10) };
        var tokens = new List<AuthenticationToken>
        {
            new() { Name = "access_token", Value = "access-1" },
            new() { Name = "expires_at", Value = _time.GetUtcNow().Add(left).ToString("o") },
        };
        if (refreshToken is not null)
            tokens.Add(new AuthenticationToken { Name = "refresh_token", Value = refreshToken });
        properties.StoreTokens(tokens);
        return await _tickets.StoreAsync(new AuthenticationTicket(principal, properties, AdminSession.CookieScheme));
    }

    private async Task<string?> StoredAsync(string key, string token) =>
        (await _tickets.RetrieveAsync(key))?.Properties.GetTokenValue(token);

    private void Renews(string subject = "user") => _endpoint.Answer(HttpStatusCode.OK, new
    {
        access_token = "access-2",
        refresh_token = "refresh-2",
        id_token = Provider.Token(subject, audience: "hms-admin"),
        expires_in = 300,
    });

    [Fact]
    public async Task A_fresh_token_is_left_alone()
    {
        var key = await SignedInAsync(TimeSpan.FromMinutes(4));

        var check = await _refresher.EnsureFreshAsync(key, Token);

        Assert.Equal(SessionStatus.Valid, check.Status);
        Assert.Empty(_endpoint.Requests);
    }

    [Fact]
    public async Task Near_the_end_the_tokens_and_the_roles_are_renewed()
    {
        var key = await SignedInAsync(TimeSpan.FromSeconds(90));
        _accounts.Role = AppRoles.Developer;
        Renews();

        var check = await _refresher.EnsureFreshAsync(key, Token);

        Assert.Equal(SessionStatus.Valid, check.Status);
        Assert.True(check.Principal!.IsInRole(AppRoles.Developer));
        Assert.False(check.Principal.IsInRole(AppRoles.Admin));
        Assert.Equal(key, check.Principal.FindFirst(AdminSession.SessionClaim)!.Value);
        Assert.Equal("refresh-2", await StoredAsync(key, "refresh_token"));
        Assert.Contains("grant_type=refresh_token", Assert.Single(_endpoint.Requests));
    }

    [Fact]
    public async Task Parallel_requests_renew_once()
    {
        var key = await SignedInAsync(TimeSpan.Zero);
        Renews();

        var checks = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => _refresher.EnsureFreshAsync(key, Token), Token)));

        Assert.All(checks, c => Assert.Equal(SessionStatus.Valid, c.Status));
        Assert.Single(_endpoint.Requests);
    }

    [Fact]
    public async Task A_refused_renewal_ends_the_session()
    {
        var key = await SignedInAsync(TimeSpan.FromSeconds(30));
        _endpoint.Answer(HttpStatusCode.BadRequest, new { error = "invalid_grant" });

        Assert.Equal(SessionStatus.Ended, (await _refresher.EnsureFreshAsync(key, Token)).Status);
        Assert.Null(await _tickets.RetrieveAsync(key));
    }

    [Fact]
    public async Task A_renewal_without_an_identity_token_ends_the_session()
    {
        var key = await SignedInAsync(TimeSpan.FromSeconds(30));
        _endpoint.Answer(HttpStatusCode.OK, new { access_token = "access-2", expires_in = 300 });

        Assert.Equal(SessionStatus.Ended, (await _refresher.EnsureFreshAsync(key, Token)).Status);
        Assert.Null(await _tickets.RetrieveAsync(key));
    }

    [Fact]
    public async Task Signing_in_again_over_a_live_session_keeps_its_key()
    {
        var key = await SignedInAsync(TimeSpan.FromMinutes(4));
        var again = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "user")], "test")),
            new AuthenticationProperties { ExpiresUtc = _time.GetUtcNow().AddHours(10) }, AdminSession.CookieScheme);

        await _tickets.RenewAsync(key, again);

        var stored = (await _tickets.RetrieveAsync(key))!;
        Assert.Equal(key, Assert.Single(stored.Principal.FindAll(AdminSession.SessionClaim)).Value);
    }

    [Fact]
    public async Task A_token_of_another_person_ends_the_session()
    {
        var key = await SignedInAsync(TimeSpan.Zero);
        Renews(subject: "somebody-else");

        Assert.Equal(SessionStatus.Ended, (await _refresher.EnsureFreshAsync(key, Token)).Status);
    }

    [Theory]
    [InlineData(60, SessionStatus.Valid)]
    [InlineData(0, SessionStatus.Unavailable)]
    public async Task An_unreachable_provider_leaves_the_session_until_the_token_ends(int seconds,
        SessionStatus expected)
    {
        var key = await SignedInAsync(TimeSpan.FromSeconds(seconds));
        _endpoint.Fail();

        Assert.Equal(expected, (await _refresher.EnsureFreshAsync(key, Token)).Status);
        Assert.NotNull(await _tickets.RetrieveAsync(key));
    }

    [Fact]
    public async Task Without_a_refresh_token_the_session_ends_with_the_access_token()
    {
        var key = await SignedInAsync(TimeSpan.FromMinutes(1), refreshToken: null);

        Assert.Equal(SessionStatus.Valid, (await _refresher.EnsureFreshAsync(key, Token)).Status);
        _time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(SessionStatus.Ended, (await _refresher.EnsureFreshAsync(key, Token)).Status);
    }

    [Fact]
    public async Task A_cancelled_renewal_changes_nothing_and_the_next_one_runs()
    {
        var key = await SignedInAsync(TimeSpan.Zero);
        _endpoint.Hang();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var renewal = _refresher.EnsureFreshAsync(key, cancel.Token);
        await _endpoint.Called.WaitAsync(Token);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => renewal);
        Assert.Equal("refresh-1", await StoredAsync(key, "refresh_token"));
        Renews();
        Assert.Equal(SessionStatus.Valid, (await _refresher.EnsureFreshAsync(key, Token)).Status);
    }

    [Fact]
    public async Task The_circuit_loses_its_identity_when_the_session_ends()
    {
        var key = await SignedInAsync(TimeSpan.FromMinutes(4));
        var user = (await _tickets.RetrieveAsync(key))!.Principal;
        using var state = new SessionAuthenticationStateProvider(NullLoggerFactory.Instance, _refresher);

        Assert.True(await state.ValidateAsync(user, Token));
        await _tickets.RemoveAsync(key);
        Assert.False(await state.ValidateAsync(user, Token));
    }

    [Fact]
    public async Task The_circuit_gets_new_roles()
    {
        var key = await SignedInAsync(TimeSpan.Zero);
        var user = (await _tickets.RetrieveAsync(key))!.Principal;
        _accounts.Role = AppRoles.User;
        Renews();
        using var state = new SessionAuthenticationStateProvider(NullLoggerFactory.Instance, _refresher);
        ClaimsPrincipal? published = null;
        state.AuthenticationStateChanged += task => published = task.Result.User;

        Assert.True(await state.ValidateAsync(user, Token));

        Assert.True(published!.IsInRole(AppRoles.User));
    }

    [Fact]
    public async Task Stored_tickets_expire_and_stay_removed()
    {
        var key = await SignedInAsync(TimeSpan.FromMinutes(5));
        var ticket = (await _tickets.RetrieveAsync(key))!;
        _time.Advance(TimeSpan.FromHours(11));

        Assert.Null(await _tickets.RetrieveAsync(key));
        await _tickets.RenewAsync(key, ticket);
        Assert.Null(await _tickets.RetrieveAsync(key));
    }

    [Theory]
    [InlineData("/hotel-rooms?x=1", "/hotel-rooms?x=1")]
    [InlineData(null, "/")]
    [InlineData("https://elsewhere.test", "/")]
    [InlineData("//elsewhere.test", "/")]
    [InlineData("/\\elsewhere.test", "/")]
    [InlineData("/a\r\nb", "/")]
    public void Return_addresses_are_paths_of_this_site(string? value, string expected) =>
        Assert.Equal(expected, AdminSession.LocalPath(value));

    private sealed class Options(OpenIdConnectOptions value) : IOptionsMonitor<OpenIdConnectOptions>
    {
        public OpenIdConnectOptions CurrentValue => value;

        public OpenIdConnectOptions Get(string? name)
        {
            Assert.Equal("oidc-test", name);
            return value;
        }

        public IDisposable? OnChange(Action<OpenIdConnectOptions, string?> listener) => null;
    }

    private sealed class SettableTime : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class TokenEndpoint : HttpMessageHandler
    {
        private Func<CancellationToken, Task<HttpResponseMessage>> _answer = _ => throw new HttpRequestException("none");

        public List<string> Requests { get; } = [];

        public SemaphoreSlim Called { get; } = new(0);

        public void Answer(HttpStatusCode status, object body) => _answer = async ct =>
        {
            await Task.Yield();
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
            };
        };

        public void Fail() => _answer = _ => throw new HttpRequestException("secret socket detail");

        public void Hang() => _answer = async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            lock (Requests)
                Requests.Add(body);
            Called.Release();
            return await _answer(cancellationToken);
        }
    }
}
