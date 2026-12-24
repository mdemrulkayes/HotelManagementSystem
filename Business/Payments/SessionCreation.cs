namespace Business.Payments;

/// <summary>The outcome of <see cref="IPaymentGateway.CreateSessionAsync"/>. <see cref="Detail"/> is for logs only.</summary>
public sealed record SessionCreation(SessionCreationKind Kind, string? SessionId = null, string? Url = null,
    string? Detail = null)
{
    public static SessionCreation Created(string sessionId, string url) => new(SessionCreationKind.Created, sessionId, url);

    public static SessionCreation KeyInUse() => new(SessionCreationKind.KeyInUse);

    public static SessionCreation Refused(string detail) => new(SessionCreationKind.Refused, Detail: detail);

    public static SessionCreation Unknown(string detail) => new(SessionCreationKind.Unknown, Detail: detail);
}
