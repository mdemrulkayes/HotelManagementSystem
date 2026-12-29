namespace Business.Payments;

/// <summary>The outcome of <see cref="IPaymentGateway.GetPaymentAsync"/>.</summary>
public sealed record PaymentIntentLookup(ProviderLookupKind Kind, PaymentIntentInfo? Payment = null)
{
    public static PaymentIntentLookup Found(PaymentIntentInfo payment) => new(ProviderLookupKind.Found, payment);

    public static PaymentIntentLookup NotFound() => new(ProviderLookupKind.NotFound);

    public static PaymentIntentLookup Unavailable() => new(ProviderLookupKind.Unavailable);
}
