using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace HotelManagementSystem.IntegrationTests.Infrastructure;

/// <summary>A sign-in provider the API is configured with. Its tokens are checked by the real bearer handler.</summary>
internal interface IApiProvider
{
    string Key { get; }

    IEnumerable<KeyValuePair<string, string>> Settings();

    /// <summary>Replaces the provider's metadata download, or null to download it from the provider.</summary>
    IConfigurationManager<OpenIdConnectConfiguration>? Metadata { get; }
}

/// <summary>
/// A provider whose signing key lives in the test, so that tokens can say anything. Everything else, from the
/// bearer handler to the account rules and the database, is the real code. The Keycloak tests cover the real provider.
/// </summary>
internal sealed class LocalProvider : IApiProvider
{
    public const string Audience = "hms-api";

    /// <summary>The provider of most tests. One key pair for the run.</summary>
    public static LocalProvider Primary { get; } = new("local");

    public LocalProvider(string key, IReadOnlyDictionary<string, string>? roleMappings = null)
    {
        Key = key;
        _roleMappings = roleMappings ?? new Dictionary<string, string>();
        Authority = $"https://{key}.example.test/realm";
        SigningKey = new RsaSecurityKey(RSA.Create(2048)) { KeyId = key + "-key" };
        var configuration = new OpenIdConnectConfiguration { Issuer = Authority };
        configuration.SigningKeys.Add(SigningKey);
        Metadata = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
    }

    private readonly IReadOnlyDictionary<string, string> _roleMappings;

    public string Key { get; }

    public string Authority { get; }

    public SecurityKey SigningKey { get; }

    public IConfigurationManager<OpenIdConnectConfiguration>? Metadata { get; }

    public IEnumerable<KeyValuePair<string, string>> Settings()
    {
        var prefix = $"Authentication:Providers:{Key}:";
        yield return new(prefix + "DisplayName", "Local " + Key);
        yield return new(prefix + "Authority", Authority);
        yield return new(prefix + "Audience", Audience);
        yield return new(prefix + "GuestClientId", "hms-guest");
        yield return new(prefix + "AdminClientId", "hms-admin");
        yield return new(prefix + "RoleClaim", "roles");
        yield return new(prefix + "AccountUrl", Authority + "/account");
        foreach (var (from, to) in _roleMappings)
            yield return new(prefix + "RoleMappings:" + from, to);
    }

    /// <summary>An access token as Keycloak issues it: <c>sub</c>, email, verification mark, name and a flat roles claim.</summary>
    public string Token(string subject, string? email = null, bool emailVerified = true, string? name = null,
        string[]? roles = null, string audience = Audience, TimeSpan? lifetime = null,
        IEnumerable<Claim>? extraClaims = null, SecurityKey? signingKey = null, string? issuer = null)
    {
        var claims = new List<Claim> { new("sub", subject) };
        if (email is not null)
        {
            claims.Add(new Claim("email", email));
            claims.Add(new Claim("email_verified", emailVerified ? "true" : "false", ClaimValueTypes.Boolean));
        }

        if (name is not null)
            claims.Add(new Claim("name", name));
        claims.AddRange(extraClaims ?? []);
        foreach (var role in roles ?? [])
            claims.Add(new Claim("roles", role));

        var expires = DateTime.UtcNow + (lifetime ?? TimeSpan.FromMinutes(5));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer ?? Authority,
            Audience = audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = expires.AddHours(-1),
            NotBefore = expires.AddHours(-1),
            Expires = expires,
            SigningCredentials = new SigningCredentials(signingKey ?? SigningKey, SecurityAlgorithms.RsaSha256),
        });
    }

    public static void Register(IServiceCollection services, IApiProvider provider)
    {
        if (provider.Metadata is { } metadata)
            services.PostConfigure<JwtBearerOptions>("provider-" + provider.Key,
                options => options.ConfigurationManager = metadata);
    }
}
