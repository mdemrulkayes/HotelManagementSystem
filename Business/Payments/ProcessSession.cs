using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Business.Payments;

/// <summary>
/// The only code that confirms a booking (architecture 6.4). Callers: the webhook, the return page (<see cref="CheckPayment"/>),
/// <see cref="AbandonCheckout"/> and <see cref="SettleHold"/>. The session is always read from the provider; nothing
/// but its id comes from outside. Everything is decided inside the room lock with the clock read after it.
/// </summary>
public sealed class ProcessSession(
    IPaymentGateway gateway,
    IDbContextFactory<CoreDbContext> contexts,
    RoomLock rooms,
    ILogger<ProcessSession> logger)
{
    private sealed record Known(int RoomId, decimal Total);

    public async Task<ProcessResult> HandleAsync(string sessionId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return new ProcessResult(ProcessOutcome.NotFound);

        var lookup = await gateway.GetSessionAsync(sessionId, ct);
        if (lookup.Kind == SessionLookupKind.Unavailable || lookup is not { Kind: SessionLookupKind.Found, Session: { } session })
            return new ProcessResult(lookup.Kind == SessionLookupKind.NotFound ? ProcessOutcome.NotFound : ProcessOutcome.Unavailable);

        if (!session.Paid)
            return new ProcessResult(ProcessOutcome.NotPaid, session.State);

        // Step 1: the session must describe exactly this booking, in dollars, for the stored total.
        if (session.BookingId is not { } bookingId)
            return Reject(session, "it names no booking");
        Known? known;
        await using (var db = await contexts.CreateDbContextAsync(ct))
        {
            known = await db.Bookings.AsNoTracking().Where(b => b.Id == bookingId)
                .Select(b => new Known(b.RoomId, b.Total)).SingleOrDefaultAsync(ct);
        }

        if (known is null)
            return Reject(session, "the booking does not exist");
        if (!string.Equals(session.Currency, BookingRules.ProviderCurrency, StringComparison.Ordinal))
            return await RejectForReviewAsync(session, bookingId, "the currency is wrong", ct);
        if (session.AmountTotalCents != BookingRules.ToCents(known.Total))
            return await RejectForReviewAsync(session, bookingId, "the amount is wrong", ct);

        var outcome = await rooms.RunAsync(known.RoomId, (locked, token) => ConfirmAsync(locked, session, bookingId, known, token), ct);
        logger.LogInformation("Payment session {SessionId} for booking {BookingId} processed: {Outcome}", sessionId, bookingId, outcome);
        return new ProcessResult(outcome, session.State, true);
    }

    /// <summary>
    /// Money was taken for a known booking but not as quoted: nothing is confirmed, and the booking is marked for an
    /// Admin once (an existing note is never replaced). The note holds the session id and the reason, no guest details.
    /// </summary>
    private async Task<ProcessResult> RejectForReviewAsync(PaymentSession session, int bookingId, string reason, CancellationToken ct)
    {
        var note = $"Paid session {session.Id} was not accepted: {reason}.";
        if (note.Length > Booking.ReviewNoteMaxLength)
            note = note[..Booking.ReviewNoteMaxLength];
        await using var db = await contexts.CreateDbContextAsync(ct);
        await db.Bookings.Where(b => b.Id == bookingId && !b.NeedsReview && b.LegacyIsPaid == null)
            .ExecuteUpdateAsync(u => u.SetProperty(b => b.NeedsReview, true).SetProperty(b => b.ReviewNote, note), ct);
        return Reject(session, reason);
    }

    private ProcessResult Reject(PaymentSession session, string reason)
    {
        // Ids only: never the body, the guest or the key.
        logger.LogWarning("Payment session {SessionId} was not trusted: {Reason}", session.Id, reason);
        return new ProcessResult(ProcessOutcome.Rejected, session.State, true);
    }

    private async Task<ProcessOutcome> ConfirmAsync(LockedRoom locked, PaymentSession session, int bookingId, Known known,
        CancellationToken ct)
    {
        var db = locked.Db;
        var now = locked.NowUtc;
        // Nothing tracked before the lock is reused.
        var booking = await db.Bookings.SingleOrDefaultAsync(b => b.Id == bookingId && b.RoomId == known.RoomId, ct);
        if (booking is null || booking.Total != known.Total)
            return ProcessOutcome.Rejected;

        // A settled legacy booking was paid and checked by the old checkout; it grants and changes nothing here.
        if (booking.LegacyIsPaid is not null)
            return ProcessOutcome.Rejected;

        // Step 3.
        if (booking.PaymentReceivedUtc is not null)
            return ProcessOutcome.AlreadyProcessed;

        // Step 4, always, live holds included. The booking itself does not count.
        var taken = await db.Bookings.AsNoTracking()
            .Where(BookingRules.Blocks(booking.CheckIn, booking.CheckOut, now))
            .AnyAsync(b => b.RoomId == booking.RoomId && b.Id != booking.Id, ct);

        var outcome = ProcessOutcome.Confirmed;
        switch (booking.Status)
        {
            case BookingStatus.Pending when BookingRules.IsHoldLive(booking, now):
                // Step 5.
                if (taken)
                    outcome = Refund(booking, now);
                else
                    BookingRules.Confirm(booking, now, ChangedBy.System);
                break;

            case BookingStatus.Pending:
            case BookingStatus.Expired:
                // Step 6 (lapsed hold, or expired: a late payment).
                if (!taken && await CanHonourLateAsync(db, booking, now, ct))
                    BookingRules.Confirm(booking, now, ChangedBy.System);
                else
                    outcome = Refund(booking, now);
                break;

            case BookingStatus.Cancelled:
                // Cancelled without a recorded payment cannot happen through this code; money must still go back.
                logger.LogWarning("Payment for booking {BookingId} arrived after it was cancelled; refund started", booking.Id);
                outcome = ProcessOutcome.Refunding;
                if (booking.RefundState == RefundState.None)
                    BookingRules.RefundPaymentOnly(booking, now, ChangedBy.System);
                break;

            default:
                // Confirmed, CheckedIn or CheckedOut without a payment record: the stay already stands. Record the money, change nothing else.
                logger.LogWarning("Payment for booking {BookingId} arrived while it was {Status}; recorded, no status change",
                    booking.Id, booking.Status);
                outcome = ProcessOutcome.AlreadyProcessed;
                break;
        }

        // Step 8: payment references, history (written by the rules) and the confirmation email, in one save.
        RecordPayment(booking, session, now);
        if (outcome == ProcessOutcome.Confirmed)
            QueueConfirmationEmail(db, booking, now);
        await db.SaveChangesAsync(ct);
        return outcome;
    }

    private static ProcessOutcome Refund(Booking booking, DateTime now)
    {
        // Expired already with a refund under way (cannot normally be): keep the status, do not start a second refund.
        if (booking.RefundState == RefundState.None)
            BookingRules.ExpireForRefund(booking, now, ChangedBy.System);
        return ProcessOutcome.Refunding;
    }

    /// <summary>Room and hotel active, not deleted, and check-in not past in the hotel's own time zone (6.4 step 6).</summary>
    private static async Task<bool> CanHonourLateAsync(CoreDbContext db, Booking booking, DateTime now, CancellationToken ct)
    {
        var room = await db.HotelRooms.AsNoTracking().Where(r => r.Id == booking.RoomId)
            .Select(r => new { r.IsActive, r.IsDeleted, HotelActive = r.Hotel!.IsActive, r.Hotel.TimeZoneId })
            .SingleOrDefaultAsync(ct);
        if (room is null || !room.IsActive || room.IsDeleted || !room.HotelActive)
            return false;
        var today = HotelClock.Today(room.TimeZoneId, new DateTimeOffset(now, TimeSpan.Zero));
        return booking.CheckIn >= today;
    }

    private static void RecordPayment(Booking booking, PaymentSession session, DateTime now)
    {
        booking.PaymentReceivedUtc = now;
        booking.PaymentSettledUtc ??= now;
        booking.CheckoutUrl = null;
        booking.StripeSessionId ??= session.Id;
        if (session.PaymentIntentId is { Length: > 0 and <= Booking.PaymentIntentIdMaxLength } intent)
            booking.PaymentIntentId ??= intent;
    }

    /// <summary>
    /// CONFIRMATION EMAIL (architecture 6.4 step 8, 6.7): slice 5 writes the <c>EmailMessages</c> row of kind Confirmation
    /// here, in the confirming transaction. The table does not exist yet, so nothing is written.
    /// </summary>
    private static void QueueConfirmationEmail(CoreDbContext db, Booking booking, DateTime now)
    {
    }
}
