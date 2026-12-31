namespace Business.Payments;

/// <summary>The outcome of <see cref="IPaymentGateway.GetSessionAsync"/>.</summary>
public sealed record SessionLookup(SessionLookupKind Kind, PaymentSession? Session = null)
{
    public static SessionLookup Found(PaymentSession session) => new(SessionLookupKind.Found, session);

    public static SessionLookup NotFound() => new(SessionLookupKind.NotFound);

    public static SessionLookup Unavailable() => new(SessionLookupKind.Unavailable);
}
