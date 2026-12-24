using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;
using DataAccess.Data;
using BookingStatus = DataAccess.Data.BookingStatus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Business.Bookings;

/// <summary>
/// Marks the caller's order paid and confirmed, after the payment provider confirms it. Temporary: slice 4
/// replaces it with <c>ProcessSession</c>.
/// </summary>
public sealed class VerifyOrderPayment(
    IDbContextFactory<CoreDbContext> contexts,
    ICheckoutSessionReader sessions,
    ILogger<VerifyOrderPayment> logger)
{
    public async Task<RoomOrderDTO> HandleAsync(Actor actor, int orderId, CancellationToken ct)
    {
        OrderAccess.Require(actor);

        await using var db = await contexts.CreateDbContextAsync(ct);
        var order = await db.Bookings
            .SingleOrDefaultAsync(o => o.Id == orderId && o.UserId == actor.UserId, ct)
            ?? throw new AppException(ErrorCodes.NotFound, "Booking not found.");
        if (order.PaymentReceivedUtc is not null || order.LegacyIsPaid == true)
            return order.ToDto();

        // One payment pays one order: only the first order that names a session can use it.
        if (await db.Bookings.AnyAsync(
                o => o.UserId == actor.UserId && o.StripeSessionId == order.StripeSessionId && o.Id < order.Id, ct))
            throw NotConfirmed(orderId, "session used by an earlier order");

        var session = await sessions.GetAsync(order.StripeSessionId ?? "", ct)
            ?? throw NotConfirmed(orderId, "no such session");
        if (!string.Equals(session.Id, order.StripeSessionId, StringComparison.Ordinal)
            || !string.Equals(session.ClientReferenceId, actor.UserId, StringComparison.Ordinal))
            throw NotConfirmed(orderId, "session of another order");
        if (session.PaymentStatus != "paid")
            throw NotConfirmed(orderId, "not paid");
        if (!string.Equals(session.Currency, "usd", StringComparison.OrdinalIgnoreCase)
            || session.AmountTotal != (long)order.Total * 100)
            throw NotConfirmed(orderId, "amount or currency differs");

        var now = DateTime.UtcNow;
        order.PaymentReceivedUtc = now;
        order.PaymentSettledUtc = now;
        order.Status = BookingStatus.Confirmed;
        await db.SaveChangesAsync(ct);

        return order.ToDto();
    }

    private AppException NotConfirmed(int orderId, string reason)
    {
        logger.LogWarning("Payment of order {OrderId} was not confirmed: {Reason}", orderId, reason);
        return new AppException(ErrorCodes.NotAllowed, "The payment for this booking could not be confirmed.");
    }
}
