using System;
using System.Collections.Generic;
using System.Linq;
using Common.Contracts.Accounts;

namespace Business.Accounts;

/// <summary>
/// The part of the <c>Authentication</c> configuration section that accounts and E1 use. The hosts bind and validate it.
/// </summary>
public sealed class AccountOptions
{
    public const string Section = "Authentication";

    /// <summary>By provider key. The key is permanent: it is stored with every linked account.</summary>
    public Dictionary<string, AccountProviderOptions> Providers { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The providers as E1 shows them to anyone: no secrets, audiences or claim settings.</summary>
    public IReadOnlyList<AuthProviderInfo> PublicProviders() => Providers
        .OrderBy(p => p.Key, StringComparer.Ordinal)
        .Select(p => new AuthProviderInfo(p.Key, p.Value.DisplayName, p.Value.Authority, p.Value.GuestClientId,
            p.Value.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries), p.Value.SupportsRegistration))
        .ToList();
}
