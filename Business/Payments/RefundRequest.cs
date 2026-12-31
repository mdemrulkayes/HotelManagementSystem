namespace Business.Payments;

/// <summary>A refund of part or all of a payment. The key is <c>hms-refund-{BookingId}-{RefundAttempt}</c>.</summary>
public sealed record RefundRequest(int BookingId, string PaymentIntentId, long AmountCents, string IdempotencyKey);
