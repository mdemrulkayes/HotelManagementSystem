using System.Collections.Generic;

namespace Common.Contracts.Accounts;

/// <summary>A sign-in provider as the guest site uses it.</summary>
public sealed record AuthProviderInfo(string Key, string DisplayName, string Authority, string ClientId,
    IReadOnlyList<string> Scopes, bool SupportsRegistration);
