namespace Common.Contracts.Accounts;

/// <summary>Authorization policy names of the API (architecture 4.4).</summary>
public static class AuthPolicies
{
    /// <summary>A valid token.</summary>
    public const string SignedIn = "SignedIn";

    /// <summary>A linked account with the role User or Developer.</summary>
    public const string Guest = "Guest";
}
