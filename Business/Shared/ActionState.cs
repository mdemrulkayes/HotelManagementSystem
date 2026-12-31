namespace Business.Shared;

/// <summary>Whether an action is permitted and, when it is not, the reason to show.</summary>
public sealed record ActionState(bool Allowed, string? BlockedReason)
{
    public static ActionState Yes { get; } = new(true, null);

    public static ActionState No(string reason) => new(false, reason);
}
