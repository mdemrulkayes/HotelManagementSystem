using System.Collections.Generic;

namespace Common.Contracts.Accounts;

/// <summary>What the guest site needs before anyone signs in (E1).</summary>
public sealed record PublicConfig(IReadOnlyList<AuthProviderInfo> Providers, bool PaymentsSimulated);
