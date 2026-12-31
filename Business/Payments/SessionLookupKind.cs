namespace Business.Payments;

public enum SessionLookupKind
{
    /// <summary><see cref="SessionLookup.Session"/> is set.</summary>
    Found,

    /// <summary>The provider has no such session.</summary>
    NotFound,

    /// <summary>Unreachable, timed out or not configured: nothing is known. Never treat it as unpaid.</summary>
    Unavailable,
}
