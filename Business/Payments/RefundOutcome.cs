namespace Business.Payments;

/// <summary>What <see cref="ProcessRefund"/> did for one booking.</summary>
public enum RefundOutcome
{
    /// <summary>Nothing to do: no refund pending, or its next try is not yet due, or another worker finished it.</summary>
    NotDue,

    /// <summary>The provider confirmed that the money is back. The booking shows Refunded.</summary>
    Refunded,

    /// <summary>The refund could not be made or completed. The booking shows Failed with a reason for the Admin.</summary>
    Failed,

    /// <summary>A refund is on its way at the provider; it is read again later.</summary>
    Pending,

    /// <summary>The provider could not be reached; the next try is scheduled.</summary>
    Retrying,
}
