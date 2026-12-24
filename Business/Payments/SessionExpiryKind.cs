namespace Business.Payments;

public enum SessionExpiryKind
{
    /// <summary>The session was open and is now expired. It can no longer be paid.</summary>
    Expired,

    /// <summary>The session was not open (already complete or already expired). Read it to learn which.</summary>
    NotOpen,

    /// <summary>The provider has no such session.</summary>
    NotFound,

    /// <summary>Unreachable, timed out or not configured: the session may still be payable.</summary>
    Unavailable,
}
