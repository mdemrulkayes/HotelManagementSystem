namespace Business.Payments;

/// <summary>The outcome of <see cref="IPaymentGateway.CreateRefundAsync"/>. <see cref="Detail"/> is a short, safe reason.</summary>
public sealed record RefundCreation(RefundCreationKind Kind, RefundInfo? Refund = null, string? Detail = null)
{
    public static RefundCreation Created(RefundInfo refund) => new(RefundCreationKind.Created, refund);

    public static RefundCreation AlreadyRefunded() => new(RefundCreationKind.AlreadyRefunded);

    public static RefundCreation Refused(string detail) => new(RefundCreationKind.Refused, Detail: detail);

    public static RefundCreation Unknown(string detail) => new(RefundCreationKind.Unknown, Detail: detail);
}
