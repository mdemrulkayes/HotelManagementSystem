using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Payments;

/// <summary>
/// The write that ends an unpaid checkout: Pending becomes Expired, and the booking is marked settled when no payment
/// can arrive any more. Shared by <see cref="AbandonCheckout"/> and <see cref="SettleHold"/>. The provider is called
/// before, never inside; the state is checked again inside the room lock.
/// </summary>
public sealed class ReleaseHold(RoomLock rooms)
{
    /// <param name="bookingId">The booking.</param>
    /// <param name="roomId">Its room (read by projection before).</param>
    /// <param name="sessionId">The session the caller dealt with at the provider; null when none was stored.</param>
    /// <param name="sessionClosed">That session is expired at the provider (or unknown to it): no payment can come.</param>
    /// <param name="onlyLapsed">The hold worker acts only on a lapsed hold; a guest's abandon acts on a live one too.</param>
    /// <param name="noSessionGraceOver">No session was stored and the grace after the hold is over, so none can exist.</param>
    /// <returns>True when the booking now is Expired or settled by this call.</returns>
    public Task<bool> RunAsync(int bookingId, int roomId, string? sessionId, bool sessionClosed, bool onlyLapsed,
        bool noSessionGraceOver, ChangedBy by, CancellationToken ct) =>
        rooms.RunAsync(roomId, async (locked, token) =>
        {
            var booking = await locked.Db.Bookings.SingleOrDefaultAsync(b => b.Id == bookingId && b.RoomId == roomId, token);
            // Anything that changed since the caller looked wins: paid, confirmed, cancelled, legacy, already settled.
            if (booking is null || booking.LegacyIsPaid is not null || booking.PaymentReceivedUtc is not null
                || booking.Status is not (BookingStatus.Pending or BookingStatus.Expired))
                return false;

            // Settled only for the very session that was closed, or when no session can exist.
            var settle = booking.StripeSessionId is null
                ? noSessionGraceOver
                : sessionClosed && booking.StripeSessionId == sessionId;

            var changed = false;
            if (booking.Status == BookingStatus.Pending)
            {
                if (onlyLapsed && BookingRules.IsHoldLive(booking, locked.NowUtc))
                    return false;
                BookingRules.Expire(booking, locked.NowUtc, by, settle);
                changed = true;
            }
            else if (settle && booking.PaymentSettledUtc is null)
            {
                booking.PaymentSettledUtc = locked.NowUtc;
                booking.CheckoutUrl = null;
                changed = true;
            }

            if (changed)
                await locked.Db.SaveChangesAsync(token);
            return changed;
        }, ct);
}
