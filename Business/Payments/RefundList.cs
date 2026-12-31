using System.Collections.Generic;

namespace Business.Payments;

/// <summary>
/// The outcome of <see cref="IPaymentGateway.ListRefundsAsync"/>: every refund of a payment, including those made in the
/// provider's dashboard. A list that may be incomplete is <see cref="ProviderLookupKind.Unavailable"/>, never partial,
/// because a missing refund would let money go out twice.
/// </summary>
public sealed record RefundList(ProviderLookupKind Kind, IReadOnlyList<RefundInfo>? Refunds = null)
{
    public static RefundList Found(IReadOnlyList<RefundInfo> refunds) => new(ProviderLookupKind.Found, refunds);

    public static RefundList NotFound() => new(ProviderLookupKind.NotFound);

    public static RefundList Unavailable() => new(ProviderLookupKind.Unavailable);
}
