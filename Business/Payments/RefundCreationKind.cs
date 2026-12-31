namespace Business.Payments;

/// <summary>How requesting a refund ended (architecture 6.6 steps 4 and 5).</summary>
public enum RefundCreationKind
{
    /// <summary>A refund exists (new, or the same one a repeat with the key returns): <see cref="RefundCreation.Refund"/> is set.</summary>
    Created,

    /// <summary>The provider says the payment is already fully refunded. Read the refunds again (step 3).</summary>
    AlreadyRefunded,

    /// <summary>A definite refusal: no refund was made. <see cref="RefundCreation.Detail"/> is a short reason for the admin.</summary>
    Refused,

    /// <summary>Timeout, connection error, 5xx, rate limit, or the same key still running: a refund may or may not exist. Start again from step 1.</summary>
    Unknown,
}
