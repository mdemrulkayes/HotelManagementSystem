using System.Collections.Generic;

namespace Business.Shared;

/// <summary>The linked account a use case is called for.</summary>
public sealed record Actor(string UserId, string Name, IReadOnlySet<string> Roles);
