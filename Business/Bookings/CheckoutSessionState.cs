namespace Business.Bookings;

/// <summary>The facts of a checkout session that verification needs. The amount is in cents.</summary>
public sealed record CheckoutSessionState(string Id, string? ClientReferenceId, string? PaymentStatus,
    long? AmountTotal, string? Currency);
