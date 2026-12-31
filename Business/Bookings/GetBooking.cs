using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Bookings;

/// <summary>
/// E11, and the answer of E12 and E13 after their action: one booking of the caller. A booking of someone else, or
/// none, is <c>not_found</c>. A Pending booking whose hold has lapsed is reported as Expired before the worker stores it.
/// </summary>
public sealed class GetBooking(IDbContextFactory<CoreDbContext> contexts, TimeProvider time)
{
    public async Task<BookingResult> HandleAsync(Actor actor, int bookingId, CancellationToken ct)
    {
        actor.RequireRole(AppRoles.User, AppRoles.Developer);
        await using var db = await contexts.CreateDbContextAsync(ct);

        var booking = await db.Bookings.AsNoTracking()
            .Where(b => b.Id == bookingId && b.UserId == actor.UserId)
            .Select(b => new
            {
                Booking = b, RoomName = b.Room!.Name, HotelName = b.Room.Hotel!.Name,
                ReviewStars = db.Reviews.Where(r => r.BookingId == b.Id).Select(r => (int?)r.Stars).FirstOrDefault(),
            }).SingleOrDefaultAsync(ct)
            ?? throw new AppException(ErrorCodes.NotFound, "Booking not found.");

        var b = booking.Booking;
        var now = time.GetUtcNow().UtcDateTime;
        var live = BookingRules.IsHoldLive(b, now);
        return new BookingResult(b.Id, BookingRules.Reference(b.Id), BookingRules.ShownStatus(b, now),
            b.RefundState.ToContract(), b.PaymentReceivedUtc is not null,
            live ? DateTime.SpecifyKind(b.HoldExpiresUtc!.Value, DateTimeKind.Utc) : null,
            live ? b.CheckoutUrl : null, b.RoomId, booking.RoomName, booking.HotelName, b.CheckIn, b.CheckOut,
            b.Guests, BookingRules.Nights(b.CheckIn, b.CheckOut), b.NightlyRate, b.Subtotal, b.TaxPercent, b.Tax,
            b.Total, BookingRules.Currency,
            ReviewRules.BlockedReason(b.Status, booking.ReviewStars is not null) is null, booking.ReviewStars);
    }
}
