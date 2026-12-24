using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Bookings;

/// <summary>
/// Stores an unpaid room order for the caller. Temporary: slice 4 replaces it with <c>CreateBooking</c>.
/// </summary>
public sealed class CreateOrder(IDbContextFactory<CoreDbContext> contexts)
{
    private const int SessionIdMaxLength = 255;

    public async Task<RoomOrderDTO> HandleAsync(Actor actor, RoomOrderDTO request, CancellationToken ct)
    {
        OrderAccess.Require(actor);

        var nights = (request.CheckOutDate.Date - request.CheckInDate.Date).Days;
        if (nights < 1)
            throw Invalid("checkOutDate", "Choose a date after check-in.");
        if (string.IsNullOrWhiteSpace(request.StripeSessionId) || request.StripeSessionId.Length > SessionIdMaxLength)
            throw Invalid("stripeSessionId", "The payment session is missing.");

        await using var db = await contexts.CreateDbContextAsync(ct);
        var rate = await db.HotelRooms.Where(r => r.Id == request.RoomId && r.IsActive && !r.IsDeleted)
            .Select(r => (decimal?)r.RegularRate).SingleOrDefaultAsync(ct)
            ?? throw new AppException(ErrorCodes.NotFound, "Room details not found");
        var guest = await db.Users.Where(u => u.Id == actor.UserId).Select(u => new { u.Name, u.Email })
            .SingleAsync(ct);

        var order = request.ToNewOrder();
        // Who booked and what it costs never come from the caller.
        order.UserId = actor.UserId;
        order.GuestName = guest.Name ?? actor.Name;
        order.GuestEmail = guest.Email ?? "";
        order.Total = order.Subtotal = Convert.ToInt64(rate * nights);

        db.Bookings.Add(order);
        await db.SaveChangesAsync(ct);

        return order.ToDto();
    }

    private static AppException Invalid(string field, string message) => new(ErrorCodes.ValidationFailed, message)
    {
        Errors = new Dictionary<string, string[]> { [field] = [message] },
    };
}
