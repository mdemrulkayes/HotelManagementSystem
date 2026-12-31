namespace Business.Payments;

/// <summary>What verification needs of a session read from the provider.</summary>
/// <param name="Id">The session id.</param>
/// <param name="State">Open, complete or expired.</param>
/// <param name="Paid">The provider reports the payment as paid.</param>
/// <param name="BookingId">The booking named by the session's client reference; null when it names none or not a number.</param>
/// <param name="Currency">Lower case ISO code.</param>
/// <param name="AmountTotalCents">What the session charges, in cents.</param>
/// <param name="PaymentIntentId">The payment, once there is one.</param>
public sealed record PaymentSession(string Id, SessionState State, bool Paid, int? BookingId, string? Currency,
    long? AmountTotalCents, string? PaymentIntentId);
