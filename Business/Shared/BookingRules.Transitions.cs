using System;
using Common.Contracts.Shared;
using DataAccess.Data;

namespace Business.Shared;

public static partial class BookingRules
{
    /// <summary>
    /// A new Pending booking holding its dates until <c>now + HoldDuration</c>. Rate, tax percentage, amounts and the
    /// cancellation window are fixed here and never change (M4-02, TX-02). Adds the first history row.
    /// </summary>
    public static Booking StartHold(string userId, string guestName, string? guestEmail, int roomId, DateOnly checkIn,
        DateOnly checkOut, int guests, StayPrice price, int cancellationWindowDays, DateTime nowUtc, ChangedBy by)
    {
        var booking = new Booking
        {
            UserId = userId,
            GuestName = guestName,
            GuestEmail = guestEmail,
            RoomId = roomId,
            CheckIn = checkIn,
            CheckOut = checkOut,
            Guests = guests,
            NightlyRate = price.NightlyRate,
            TaxPercent = price.TaxPercent,
            Subtotal = price.Subtotal,
            Tax = price.Tax,
            Total = price.Total,
            CancellationWindowDays = cancellationWindowDays,
            Status = BookingStatus.Pending,
            HoldExpiresUtc = nowUtc + HoldDuration,
            CreatedUtc = nowUtc,
        };
        Record(booking, BookingStatus.Pending, null, nowUtc, by);
        return booking;
    }

    /// <summary>Pending to Confirmed (verified payment), or Expired to Confirmed (late payment, room free; FR-8). The caller checked.</summary>
    public static void Confirm(Booking booking, DateTime nowUtc, ChangedBy by) =>
        Move(booking, BookingStatus.Confirmed, nowUtc, by);

    /// <summary>
    /// Pending to Expired: the hold lapsed or checkout was cancelled. <paramref name="settle"/> says that no payment can
    /// arrive any more (the session is expired at the provider, or none was ever stored), so no worker needs to look again.
    /// </summary>
    public static void Expire(Booking booking, DateTime nowUtc, ChangedBy by, bool settle)
    {
        Move(booking, BookingStatus.Expired, nowUtc, by);
        if (settle)
            Settle(booking, nowUtc);
    }

    /// <summary>
    /// A payment that cannot be honoured (dates taken, room gone): the booking is Expired, or stays so, and a full
    /// refund is pending, in one history row (architecture 6.4 step 7).
    /// </summary>
    public static void ExpireForRefund(Booking booking, DateTime nowUtc, ChangedBy by)
    {
        var expire = booking.Status != BookingStatus.Expired;
        if (expire)
            RequireMove(booking, BookingStatus.Expired);
        RequireRefundChange(booking, RefundState.None, RefundState.Pending);
        if (expire)
            booking.Status = BookingStatus.Expired;
        StartRefund(booking, nowUtc);
        Record(booking, expire ? BookingStatus.Expired : null, RefundState.Pending, nowUtc, by);
    }

    public static void CheckIn(Booking booking, DateTime nowUtc, ChangedBy by) =>
        Move(booking, BookingStatus.CheckedIn, nowUtc, by);

    public static void CheckOut(Booking booking, DateTime nowUtc, ChangedBy by) =>
        Move(booking, BookingStatus.CheckedOut, nowUtc, by);

    /// <summary>
    /// Confirmed to Cancelled. A paid booking (<see cref="IsPaid"/>) starts a full refund in the same change.
    /// Whether the person may cancel is <see cref="CanCancel"/>, which the caller applies first.
    /// </summary>
    public static void Cancel(Booking booking, DateTime nowUtc, ChangedBy by)
    {
        RequireMove(booking, BookingStatus.Cancelled);
        booking.Status = BookingStatus.Cancelled;
        var refund = IsPaid(booking) && booking.RefundState == RefundState.None;
        if (refund)
            StartRefund(booking, nowUtc);
        Record(booking, BookingStatus.Cancelled, refund ? RefundState.Pending : null, nowUtc, by);
    }

    /// <summary>Pending to Refunded, only after the provider confirms.</summary>
    public static void MarkRefunded(Booking booking, DateTime nowUtc, ChangedBy by)
    {
        RequireRefundChange(booking, RefundState.Pending, RefundState.Refunded);
        booking.RefundState = RefundState.Refunded;
        booking.RefundFailureReason = null;
        booking.RefundNextTryUtc = null;
        Record(booking, null, RefundState.Refunded, nowUtc, by);
    }

    /// <summary>Pending to Failed with the reason an admin sees.</summary>
    public static void MarkRefundFailed(Booking booking, string reason, DateTime nowUtc, ChangedBy by)
    {
        RequireRefundChange(booking, RefundState.Pending, RefundState.Failed);
        booking.RefundState = RefundState.Failed;
        booking.RefundFailureReason = reason.Length > Booking.RefundFailureReasonMaxLength
            ? reason[..Booking.RefundFailureReasonMaxLength]
            : reason;
        booking.RefundNextTryUtc = null;
        Record(booking, null, RefundState.Failed, nowUtc, by);
    }

    /// <summary>Failed to Pending for an admin's retry: forgets the refund, takes the next attempt number for the idempotency key.</summary>
    public static void RetryRefund(Booking booking, DateTime nowUtc, ChangedBy by)
    {
        RequireRefundChange(booking, RefundState.Failed, RefundState.Pending);
        booking.RefundId = null;
        booking.RefundAttempt++;
        booking.RefundFailureReason = null;
        StartRefund(booking, nowUtc);
        Record(booking, null, RefundState.Pending, nowUtc, by);
    }

    private static readonly (BookingStatus From, BookingStatus To)[] Allowed =
    [
        (BookingStatus.Pending, BookingStatus.Confirmed),
        (BookingStatus.Pending, BookingStatus.Expired),
        (BookingStatus.Expired, BookingStatus.Confirmed),
        (BookingStatus.Confirmed, BookingStatus.CheckedIn),
        (BookingStatus.Confirmed, BookingStatus.Cancelled),
        (BookingStatus.CheckedIn, BookingStatus.CheckedOut),
    ];

    private static void Move(Booking booking, BookingStatus to, DateTime nowUtc, ChangedBy by)
    {
        RequireMove(booking, to);
        booking.Status = to;
        Record(booking, to, null, nowUtc, by);
    }

    /// <summary>Nothing else is allowed (requirements, status transitions). A person who loses the race is told the status changed.</summary>
    private static void RequireMove(Booking booking, BookingStatus to)
    {
        if (!Array.Exists(Allowed, a => a.From == booking.Status && a.To == to))
            throw new AppException(ErrorCodes.StatusChanged, "This booking has changed. Please look at it again.")
            {
                CurrentStatus = booking.Status.ToContract(),
            };
    }

    private static void RequireRefundChange(Booking booking, RefundState from, RefundState to)
    {
        if (booking.RefundState != from)
            throw new AppException(ErrorCodes.NotAllowed, $"The refund cannot change from {booking.RefundState} to {to}.")
            {
                CurrentStatus = booking.Status.ToContract(),
            };
    }

    private static void StartRefund(Booking booking, DateTime nowUtc)
    {
        booking.RefundState = RefundState.Pending;
        booking.RefundTries = 0;
        booking.RefundNextTryUtc = nowUtc;
    }

    private static void Settle(Booking booking, DateTime nowUtc)
    {
        booking.PaymentSettledUtc ??= nowUtc;
        booking.CheckoutUrl = null;
    }

    /// <summary>Written in the same save as the change.</summary>
    private static void Record(Booking booking, BookingStatus? status, RefundState? refund, DateTime nowUtc, ChangedBy by) =>
        booking.StatusChanges.Add(new BookingStatusChange
        {
            Status = status,
            RefundState = refund,
            AtUtc = nowUtc,
            ActorUserId = by.UserId,
            ActorName = by.Name.Length > BookingStatusChange.ActorNameMaxLength
                ? by.Name[..BookingStatusChange.ActorNameMaxLength]
                : by.Name,
        });
}
