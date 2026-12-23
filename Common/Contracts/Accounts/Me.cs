using System.Collections.Generic;

namespace Common.Contracts.Accounts;

/// <summary>The caller (E2). <see cref="Roles"/> is empty and <see cref="Phone"/> null unless the account is linked.</summary>
public sealed record Me(string? Name, string? Email, string? Phone, IReadOnlyList<string> Roles,
    LinkStatus LinkStatus, string ProviderKey, string ProviderName, string? AccountUrl);
