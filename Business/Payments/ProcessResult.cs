namespace Business.Payments;

/// <summary>The outcome of <see cref="ProcessSession"/> and, when the session was read, the provider's state of it.</summary>
public sealed record ProcessResult(ProcessOutcome Outcome, SessionState? State = null, bool Paid = false)
{
    /// <summary>True when money for the booking is recorded, or was just handled (confirmed or refunding).</summary>
    public bool PaymentHandled => Outcome is ProcessOutcome.Confirmed or ProcessOutcome.Refunding or ProcessOutcome.AlreadyProcessed;
}
