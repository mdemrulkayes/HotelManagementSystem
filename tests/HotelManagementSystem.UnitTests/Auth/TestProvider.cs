using System.Security.Claims;
using System.Security.Cryptography;
using Business.Accounts;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace HotelManagementSystem.UnitTests.Auth;

/// <summary>A sign-in provider in memory: its signing key, its metadata and the tokens it issues.</summary>
internal sealed class TestProvider
{
    public TestProvider(string key)
    {
        Key = key;
        Authority = $"https://{key}.example.test/realm";
        SigningKey = new RsaSecurityKey(RSA.Create(2048)) { KeyId = key + "-key" };
        Metadata = new OpenIdConnectConfiguration
        {
            Issuer = Authority,
            AuthorizationEndpoint = Authority + "/authorize",
            TokenEndpoint = Authority + "/token",
            EndSessionEndpoint = Authority + "/logout",
        };
        Metadata.SigningKeys.Add(SigningKey);
    }

    public const string Audience = "hms-api";

    public string Key { get; }

    public string Authority { get; }

    public SecurityKey SigningKey { get; }

    public OpenIdConnectConfiguration Metadata { get; }

    public IConfigurationManager<OpenIdConnectConfiguration> Manager =>
        new StaticConfigurationManager<OpenIdConnectConfiguration>(Metadata);

    public IEnumerable<KeyValuePair<string, string>> Settings()
    {
        var prefix = $"Authentication:Providers:{Key}:";
        yield return new(prefix + "DisplayName", "Provider " + Key);
        yield return new(prefix + "Authority", Authority);
        yield return new(prefix + "Audience", Audience);
        yield return new(prefix + "GuestClientId", "hms-guest");
        yield return new(prefix + "AdminClientId", "hms-admin");
        yield return new(prefix + "RoleClaim", "roles");
    }

    public string Token(string subject = "user", string audience = Audience, string? issuer = null,
        TimeSpan? lifetime = null, SecurityKey? signingKey = null)
    {
        var expires = DateTime.UtcNow + (lifetime ?? TimeSpan.FromMinutes(5));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer ?? Authority,
            Audience = audience,
            Subject = new ClaimsIdentity([new Claim("sub", subject)]),
            IssuedAt = expires.AddHours(-1),
            NotBefore = expires.AddHours(-1),
            Expires = expires,
            SigningCredentials = new SigningCredentials(signingKey ?? SigningKey, SecurityAlgorithms.RsaSha256),
        });
    }
}

/// <summary>Accounts without a database: the subject says what the account is like.</summary>
internal sealed class FakeAccounts : IAccountService
{
    public List<string> Resolved { get; } = [];

    /// <summary>Roles of the subjects that are not named below.</summary>
    public string Role { get; set; } = AppRoles.User;

    public Task<AccountResolution> ResolveAsync(string providerKey, ClaimsPrincipal principal, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var subject = principal.FindFirst("sub")!.Value;
        lock (Resolved)
            Resolved.Add($"{providerKey}/{subject}");

        return subject switch
        {
            "no-account" => throw new AppException(ErrorCodes.Unauthenticated, "Sign in to continue."),
            "database-down" => throw new InvalidOperationException("secret database detail"),
            "unverified" => Task.FromResult(new AccountResolution(providerKey, LinkStatus.EmailUnverified, null,
                "Ann", "ann@example.test")),
            _ => Task.FromResult(new AccountResolution(providerKey, LinkStatus.Ok,
                new Actor("account-" + subject, "Ann", new HashSet<string> { subject == "admin" ? AppRoles.Admin : Role }),
                "Ann", "ann@example.test")),
        };
    }

    public Task<Me> GetAsync(AccountResolution account, CancellationToken ct) => Task.FromResult(new Me(account.Name,
        account.Email, null, account.Actor?.Roles.ToList() ?? [], account.LinkStatus, account.ProviderKey,
        "Provider", null));

    public Task<Me> UpdatePhoneAsync(AccountResolution account, string? phone, CancellationToken ct) =>
        throw new AppException(ErrorCodes.ValidationFailed, "Bad number.")
        {
            Errors = new Dictionary<string, string[]> { ["phone"] = ["Bad number."] },
            BookingId = 7,
        };
}
