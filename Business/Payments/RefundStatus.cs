namespace Business.Payments;

/// <summary>The provider's own status of a refund.</summary>
public enum RefundStatus
{
    Pending,
    RequiresAction,
    Succeeded,
    Failed,
    Canceled,
}
