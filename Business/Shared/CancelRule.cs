namespace Business.Shared;

/// <summary>
/// Which cancellation rule applies. The caller says so; it is never inferred from roles, so a person who is both a
/// guest and an admin cannot skip the ownership and window checks through the guest endpoint (architecture 2.2).
/// </summary>
public enum CancelRule
{
    /// <summary>The booking's owner, inside the cancellation window.</summary>
    Owner,

    /// <summary>An admin, at any time.</summary>
    Admin,
}
