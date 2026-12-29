namespace Business.Payments;

/// <summary>The outcome of <see cref="IPaymentGateway.GetRefundAsync"/>.</summary>
public sealed record RefundLookup(ProviderLookupKind Kind, RefundInfo? Refund = null)
{
    public static RefundLookup Found(RefundInfo refund) => new(ProviderLookupKind.Found, refund);

    public static RefundLookup NotFound() => new(ProviderLookupKind.NotFound);

    public static RefundLookup Unavailable() => new(ProviderLookupKind.Unavailable);
}
