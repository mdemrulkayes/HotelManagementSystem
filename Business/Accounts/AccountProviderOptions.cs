using System;
using System.Collections.Generic;

namespace Business.Accounts;

/// <summary>One provider of <c>Authentication:Providers</c> (architecture 4.3).</summary>
public sealed class AccountProviderOptions
{
    public string DisplayName { get; set; } = "";
    public string Authority { get; set; } = "";
    public string GuestClientId { get; set; } = "";
    public string Scopes { get; set; } = "openid profile email";
    public string RoleClaim { get; set; } = "";
    public string EmailClaim { get; set; } = "email";
    public string EmailVerifiedClaim { get; set; } = "email_verified";
    public string NameClaim { get; set; } = "name";

    /// <summary>Provider value to application role. When empty, the three application role names map to themselves.</summary>
    public Dictionary<string, string> RoleMappings { get; set; } = new(StringComparer.Ordinal);

    public string? AccountUrl { get; set; }
    public bool SupportsRegistration { get; set; }
}
