namespace Business.Payments;

/// <summary>A payment at the provider: how much of it was actually received.</summary>
public sealed record PaymentIntentInfo(string Id, long AmountReceivedCents, string? Currency);
