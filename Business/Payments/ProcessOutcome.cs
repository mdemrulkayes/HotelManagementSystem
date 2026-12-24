namespace Business.Payments;

/// <summary>How <see cref="ProcessSession"/> ended. Only the first two change anything.</summary>
public enum ProcessOutcome
{
    /// <summary>This call confirmed the booking.</summary>
    Confirmed,

    /// <summary>The payment is verified but cannot be honoured; the booking is Expired with a full refund pending.</summary>
    Refunding,

    /// <summary>The payment was recorded before (or only recorded now on a booking that already stands): no further change.</summary>
    AlreadyProcessed,

    /// <summary>The provider reports the session as not paid (open, expired, or an asynchronous payment still running).</summary>
    NotPaid,

    /// <summary>Not trusted: no booking, wrong booking, amount or currency, or a settled legacy booking. Nothing changed.</summary>
    Rejected,

    /// <summary>The provider has no such session.</summary>
    NotFound,

    /// <summary>The provider could not be asked. Nothing is known; try again.</summary>
    Unavailable,
}
