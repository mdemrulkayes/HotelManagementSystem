using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Bookings;

/// <summary>
/// E7: what a stay would cost and whether it is free, for a signed-in guest. Read only. It never holds anything, so
/// an answer of "available" is not a promise; checkout decides under the room lock.
/// </summary>
public sealed class GetQuote(IDbContextFactory<CoreDbContext> contexts, TimeProvider time)
{
    public async Task<Quote> HandleAsync(Actor actor, int roomId, StayQuery query, CancellationToken ct)
    {
        actor.RequireRole(AppRoles.User, AppRoles.Developer);
        await using var db = await contexts.CreateDbContextAsync(ct);

        var room = await db.HotelRooms.AsNoTracking()
            .Where(r => r.Id == roomId && r.IsActive && !r.IsDeleted && r.Hotel!.IsActive)
            .Select(r => new
            {
                r.Occupancy, r.RegularRate, r.Hotel!.TimeZoneId, r.Hotel.TaxPercent, r.Hotel.CancellationWindowDays,
            }).SingleOrDefaultAsync(ct)
            ?? throw new AppException(ErrorCodes.NotFound, "Room not found.");

        var now = time.GetUtcNow();
        var today = HotelClock.Today(room.TimeZoneId, now);
        var errors = new FieldErrors();
        BookingRules.CheckStay(errors, query.CheckIn, query.CheckOut, query.Guests, today, room.Occupancy);
        errors.ThrowIfAny();
        var checkIn = query.CheckIn!.Value;
        var checkOut = query.CheckOut!.Value;
        var guests = query.Guests!.Value;

        var blocking = await db.Bookings.AsNoTracking()
            .Where(BookingRules.Blocks(checkIn, checkOut, now.UtcDateTime)).Where(b => b.RoomId == roomId)
            .Select(b => new
            {
                b.Id, b.UserId, b.Status, b.CheckIn, b.CheckOut, b.HoldExpiresUtc, b.NightlyRate, b.TaxPercent,
                b.CancellationWindowDays,
            }).ToListAsync(ct);

        // Free when nothing blocks, or when the only blocker is the caller's own live hold for exactly these dates.
        var own = blocking.Count == 1 && blocking[0] is
        {
            Status: BookingStatus.Pending, HoldExpiresUtc: not null,
        } hold && hold.UserId == actor.UserId && hold.CheckIn == checkIn && hold.CheckOut == checkOut
            ? blocking[0] : null;
        var available = blocking.Count == 0 || own is not null;

        // A hold keeps the rate, tax and window it was made with (M4-02, TX-02).
        var nightlyRate = own?.NightlyRate ?? room.RegularRate;
        var taxPercent = own?.TaxPercent ?? room.TaxPercent;
        var window = own?.CancellationWindowDays ?? room.CancellationWindowDays;
        var nights = checkOut.DayNumber - checkIn.DayNumber;
        var price = BookingRules.Price(nightlyRate, nights, taxPercent);
        var cancelBy = BookingRules.CancelByDate(checkIn, window);

        return new Quote(roomId, checkIn, checkOut, guests, available, nights, price.NightlyRate, price.Subtotal,
            price.TaxPercent, price.Tax, price.Total, BookingRules.Currency, window, cancelBy, today <= cancelBy,
            own is null ? null : new ActiveHold(own.Id, DateTime.SpecifyKind(own.HoldExpiresUtc!.Value, DateTimeKind.Utc)),
            today);
    }
}
