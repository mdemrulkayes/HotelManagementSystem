using System;

namespace DataAccess.Data;

/// <summary>Which email a booking owes its guest. Stored as tinyint.</summary>
public enum EmailKind : byte
{
    Confirmation = 1,
    Cancellation = 2,
}

/// <summary>Stored as tinyint. A row left in <see cref="Sending"/> by a crash becomes <see cref="Failed"/>, never resent.</summary>
public enum EmailStatus : byte
{
    Pending = 1,
    Sending = 2,
    Sent = 3,
    Failed = 4,
    Off = 5,
}

/// <summary>
/// The outbox: one email a booking owes its guest, written in the same save as the booking change (architecture 6.7).
/// At most one row per booking and kind, so repeated payment notices cannot send twice (EM-01).
/// </summary>
public class EmailMessage
{
    public const int LastErrorMaxLength = 500;

    public int Id { get; set; }
    public int BookingId { get; set; }
    public EmailKind Kind { get; set; }
    public EmailStatus Status { get; set; } = EmailStatus.Pending;

    /// <summary>Failed sending attempts so far.</summary>
    public int Tries { get; set; }

    /// <summary>When the worker may next take this row; null once it is no longer waiting.</summary>
    public DateTime? NextTryUtc { get; set; }

    public string? LastError { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? SentUtc { get; set; }

    public virtual Booking? Booking { get; set; }
}
