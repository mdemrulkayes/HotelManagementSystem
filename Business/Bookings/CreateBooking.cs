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
using BookingStatus = DataAccess.Data.BookingStatus;

namespace Business.Bookings;

/// <summary>
/// E9: holds a room for the caller and opens the payment (architecture 6.2 and 6.3). Who books, the rate, tax,
/// amounts and window come from the server; the request carries only room, dates and guests. Under the room lock the
/// caller's own live hold for the same room and dates is resumed; otherwise the dates are tested and a Pending
/// booking is inserted. <see cref="CheckoutSession"/> then deals with the payment provider outside the transaction.
/// </summary>
public sealed class CreateBooking(RoomLock rooms, CheckoutSession sessions)
{
    private readonly record struct Held(int BookingId, bool Resumed);

    public async Task<CheckoutResult> HandleAsync(Actor actor, CheckoutRequest request, CancellationToken ct)
    {
        actor.RequireRole(AppRoles.User, AppRoles.Developer);

        // What can be refused without the room: missing dates, order, length, guests. Nothing is saved.
        var shape = new FieldErrors();
        BookingRules.CheckStay(shape, request.CheckIn, request.CheckOut, request.Guests, null, null);
        shape.ThrowIfAny();

        var held = await rooms.RunAsync(request.RoomId, (locked, token) => HoldAsync(locked, actor, request, token), ct);
        return await sessions.OpenAsync(held.BookingId, held.Resumed, ct);
    }

    private async Task<Held> HoldAsync(LockedRoom locked, Actor actor, CheckoutRequest request, CancellationToken ct)
    {
        var db = locked.Db;
        var room = await db.HotelRooms.AsNoTracking()
            .Where(r => r.Id == request.RoomId && r.IsActive && !r.IsDeleted && r.Hotel!.IsActive)
            .Select(r => new
            {
                r.Occupancy, r.RegularRate, r.Hotel!.TimeZoneId, r.Hotel.TaxPercent, r.Hotel.CancellationWindowDays,
            }).SingleOrDefaultAsync(ct)
            ?? throw new AppException(ErrorCodes.NotFound, "Room not found.");

        // The hotel's own date, from the clock read after the lock was granted.
        var today = HotelClock.Today(room.TimeZoneId, new DateTimeOffset(locked.NowUtc, TimeSpan.Zero));
        var errors = new FieldErrors();
        BookingRules.CheckStay(errors, request.CheckIn, request.CheckOut, request.Guests, today, room.Occupancy);
        errors.ThrowIfAny();

        var blocking = await db.Bookings.AsNoTracking()
            .Where(BookingRules.Blocks(request.CheckIn, request.CheckOut, locked.NowUtc))
            .Where(b => b.RoomId == request.RoomId)
            .Select(b => new { b.Id, b.UserId, b.Status, b.CheckIn, b.CheckOut })
            .ToListAsync(ct);

        var own = blocking.Where(b => b.UserId == actor.UserId && b.Status == BookingStatus.Pending)
            .OrderBy(b => b.Id).ToList();
        if (own.FirstOrDefault(b => b.CheckIn == request.CheckIn && b.CheckOut == request.CheckOut) is { } same)
            return new Held(same.Id, true);

        if (blocking.Count > 0)
        {
            // Only the caller's own hold for other dates stands in the way: say so, so the page can offer it.
            if (own.Count == blocking.Count)
                throw new AppException(ErrorCodes.OwnHoldExists,
                    "You are already holding this room for other dates. Finish or cancel that payment first.")
                {
                    BookingId = own[0].Id,
                };
            throw new AppException(ErrorCodes.RoomUnavailable, "This room is no longer free for those dates.");
        }

        var guest = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId)
            .Select(u => new { u.Name, u.Email }).SingleOrDefaultAsync(ct);
        var nights = request.CheckOut.DayNumber - request.CheckIn.DayNumber;
        var price = BookingRules.Price(room.RegularRate, nights, room.TaxPercent);

        var booking = BookingRules.StartHold(actor.UserId, guest?.Name ?? actor.Name, guest?.Email, request.RoomId,
            request.CheckIn, request.CheckOut, request.Guests, price, room.CancellationWindowDays, locked.NowUtc,
            ChangedBy.Person(actor));
        db.Bookings.Add(booking);
        await db.SaveChangesAsync(ct);
        return new Held(booking.Id, false);
    }
}
