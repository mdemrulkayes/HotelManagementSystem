namespace Business.Payments;

/// <summary>The outcome of <see cref="IPaymentGateway.ExpireSessionAsync"/>.</summary>
public sealed record SessionExpiry(SessionExpiryKind Kind)
{
    public static SessionExpiry Expired() => new(SessionExpiryKind.Expired);

    public static SessionExpiry NotOpen() => new(SessionExpiryKind.NotOpen);

    public static SessionExpiry NotFound() => new(SessionExpiryKind.NotFound);

    public static SessionExpiry Unavailable() => new(SessionExpiryKind.Unavailable);
}
