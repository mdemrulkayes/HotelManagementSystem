namespace Business.Payments;

/// <summary>What the refund logic needs of a refund at the provider.</summary>
/// <param name="FailureReason">The provider's reason code for a failed or canceled refund; never shown raw to guests.</param>
public sealed record RefundInfo(string Id, RefundStatus Status, long AmountCents, string? FailureReason = null)
{
    /// <summary>Money is on its way back or already back: it counts against what remains (architecture 6.6 step 3).</summary>
    public bool Counts => Status is RefundStatus.Succeeded or RefundStatus.Pending or RefundStatus.RequiresAction;
}
