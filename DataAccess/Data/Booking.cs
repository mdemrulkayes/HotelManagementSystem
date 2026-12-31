using System;
using System.Collections.Generic;

namespace DataAccess.Data;

/// <summary>
/// A stay in one room (table <c>Bookings</c>, renamed from <c>RoomOrderDetails</c>). The reference shown to people
/// is <c>HB-{Id:D6}</c>, computed and not stored. Architecture 3.1 describes every column.
/// </summary>
public class Booking
{
    public const int SessionIdMaxLength = 255;
    public const int PaymentIntentIdMaxLength = 255;
    public const int RefundIdMaxLength = 255;
    public const int RefundFailureReasonMaxLength = 500;
    public const int ReviewNoteMaxLength = 500;

    public int Id { get; set; }

    /// <summary>The account. Null when a legacy value matched no user; see <see cref="LegacyUserId"/>.</summary>
    public string? UserId { get; set; }

    /// <summary>The original <c>UserId</c> of an old order that matched no user.</summary>
    public string? LegacyUserId { get; set; }

    public int RoomId { get; set; }

    public string GuestName { get; set; } = "";
    public string? GuestEmail { get; set; }

    public DateOnly CheckIn { get; set; }
    public DateOnly CheckOut { get; set; }

    /// <summary>Null on legacy rows.</summary>
    public int? Guests { get; set; }

    /// <summary>Null on legacy rows.</summary>
    public decimal? NightlyRate { get; set; }

    public decimal TaxPercent { get; set; }
    public decimal Subtotal { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public int CancellationWindowDays { get; set; }

    public BookingStatus Status { get; set; }
    public DateTime? HoldExpiresUtc { get; set; }

    public string? StripeSessionId { get; set; }

    /// <summary>To resume payment; cleared when settled.</summary>
    public string? CheckoutUrl { get; set; }

    public string? PaymentIntentId { get; set; }

    /// <summary>Set only after verification with Stripe.</summary>
    public DateTime? PaymentReceivedUtc { get; set; }

    /// <summary>The Stripe session can no longer change. Set on every legacy row, so workers never poll old sessions.</summary>
    public DateTime? PaymentSettledUtc { get; set; }

    public RefundState RefundState { get; set; }
    public string? RefundFailureReason { get; set; }
    public string? RefundId { get; set; }

    /// <summary>Part of the refund idempotency key.</summary>
    public int RefundAttempt { get; set; }

    /// <summary>Automatic tries within the attempt.</summary>
    public int RefundTries { get; set; }

    public DateTime? RefundNextTryUtc { get; set; }

    public bool NeedsReview { get; set; }
    public string? ReviewNote { get; set; }

    /// <summary>The old <c>IsPaymentSuccessful</c>. Null on new rows. Grants nothing by itself (architecture 3.1).</summary>
    public bool? LegacyIsPaid { get; set; }

    /// <summary>Null on legacy rows.</summary>
    public DateTime? CreatedUtc { get; set; }

    public byte[] RowVersion { get; set; } = [];

    public virtual HotelRoom? Room { get; set; }
    public virtual ICollection<BookingStatusChange> StatusChanges { get; set; } = new HashSet<BookingStatusChange>();
}
