using Business.Shared;
using Common.Contracts.Accounts;

namespace Business.Accounts;

/// <summary><see cref="Actor"/> is set exactly when <see cref="LinkStatus"/> is <see cref="LinkStatus.Ok"/>.</summary>
public sealed record AccountResolution(string ProviderKey, LinkStatus LinkStatus, Actor? Actor, string? Name,
    string? Email);
