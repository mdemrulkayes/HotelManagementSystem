using System.Security.Claims;
using System.Text.Encodings.Web;
using Business.Accounts;
using Business.Shared;
using Common.Contracts.Accounts;
using HotelManagementSystem.UnitTests.Platform;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>
/// Signs a test request in from headers instead of a token, then does what the host does after validating a token:
/// resolve the account and put it on the principal.
/// </summary>
internal sealed class TestSignIn(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Scheme_ = "Test";
    public const string ProviderKey = "keycloak";
    private const string SubjectHeader = "X-Test-Sub";
    private const string RoleHeader = "X-Test-Role";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var subject = Request.Headers[SubjectHeader].ToString();
        if (subject.Length == 0)
            return AuthenticateResult.NoResult();

        var principal = Token(subject, $"{subject}@example.test", true, subject,
            Request.Headers[RoleHeader].OfType<string>().ToArray());
        // The fake account service of hosts without a database is used here when one is registered.
        var accounts = Context.RequestServices.GetRequiredService<IAccountService>();
        var account = await accounts.ResolveAsync(ProviderKey, principal, Context.RequestAborted);
        return AuthenticateResult.Success(
            new AuthenticationTicket(AccountClaims.Apply(principal, account), Scheme_));
    }

    /// <summary>The claims of a validated access token.</summary>
    public static ClaimsPrincipal Token(string subject, string? email, bool verified, string? name = null,
        params string[] roles)
    {
        var claims = new List<Claim> { new("sub", subject), new("email_verified", verified ? "true" : "false") };
        if (email is not null)
            claims.Add(new Claim("email", email));
        if (name is not null)
            claims.Add(new Claim("name", name));
        claims.AddRange(roles.Select(r => new Claim("roles", r)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme_));
    }

    /// <summary>The API with test sign-in. Without a connection string there is no database and every subject is a
    /// linked account whose id is the subject.</summary>
    public static WebApplicationFactory<Api.Program> Host(string? database = null,
        Action<IServiceCollection>? services = null, params (string Key, string Value)[] overrides)
    {
        var settings = new List<(string, string)>
        {
            ($"Authentication:Providers:{ProviderKey}:DisplayName", "Keycloak"),
            ($"Authentication:Providers:{ProviderKey}:Authority", "https://id.example.test/realms/hms"),
            ($"Authentication:Providers:{ProviderKey}:Audience", "hms-api"),
            ($"Authentication:Providers:{ProviderKey}:GuestClientId", "hms-guest"),
            ($"Authentication:Providers:{ProviderKey}:AdminClientId", "hms-admin"),
            ($"Authentication:Providers:{ProviderKey}:RoleClaim", "roles"),
            ($"Authentication:Providers:{ProviderKey}:AccountUrl", "https://id.example.test/account"),
            ($"Authentication:Providers:{ProviderKey}:SupportsRegistration", "true"),
        };
        if (database is not null)
            settings.Add(("ConnectionStrings:DBCS", database));
        settings.AddRange(overrides);

        return ApiHost.Create(overrides: [.. settings]).WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(s =>
            {
                s.AddAuthentication(Scheme_).AddScheme<AuthenticationSchemeOptions, TestSignIn>(Scheme_, null);
                s.PostConfigure<AuthenticationOptions>(o =>
                    o.DefaultScheme = o.DefaultAuthenticateScheme = o.DefaultChallengeScheme =
                        o.DefaultForbidScheme = Scheme_);
                if (database is null)
                    s.AddScoped<IAccountService, LinkedAccounts>();
                services?.Invoke(s);
            }));
    }

    public static HttpClient Client(WebApplicationFactory<Api.Program> host, string? subject = null,
        params string[] roles)
    {
        var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        if (subject is not null)
            client.DefaultRequestHeaders.Add(SubjectHeader, subject);
        if (roles.Length > 0)
            client.DefaultRequestHeaders.Add(RoleHeader, roles);
        return client;
    }

    private sealed class LinkedAccounts(IOptions<AccountOptions> options) : IAccountService
    {
        public Task<AccountResolution> ResolveAsync(string providerKey, ClaimsPrincipal principal,
            CancellationToken ct)
        {
            var subject = principal.FindFirst("sub")!.Value;
            var roles = RoleMapping.Map(principal, options.Value.Providers[providerKey]);
            return Task.FromResult(subject.StartsWith("unlinked", StringComparison.Ordinal)
                ? new AccountResolution(providerKey, LinkStatus.EmailUnverified, null, subject, null)
                : new AccountResolution(providerKey, LinkStatus.Ok, new Actor(subject, subject, roles), subject, null));
        }

        public Task<Me> GetAsync(AccountResolution account, CancellationToken ct) => throw new NotSupportedException();

        public Task<Me> UpdatePhoneAsync(AccountResolution account, string? phone, CancellationToken ct) =>
            throw new NotSupportedException();
    }
}
