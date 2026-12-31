using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Payments;

/// <summary>
/// E12, the return page: asks the provider about the caller's own booking and, if paid, lets
/// <see cref="ProcessSession"/> confirm it. Nothing is confirmed from what the browser says. The response is the booking
/// as <c>GetBooking</c> reads it; the controller does that after this action.
/// </summary>
public sealed class CheckPayment(IDbContextFactory<CoreDbContext> contexts, ProcessSession process)
{
    public async Task HandleAsync(Actor actor, int bookingId, CancellationToken ct)
    {
        actor.RequireRole(AppRoles.User, AppRoles.Developer);
        string? sessionId;
        bool done;
        await using (var db = await contexts.CreateDbContextAsync(ct))
        {
            var found = await db.Bookings.AsNoTracking().Where(b => b.Id == bookingId && b.UserId == actor.UserId)
                .Select(b => new { b.StripeSessionId, Done = b.PaymentReceivedUtc != null || b.PaymentSettledUtc != null })
                .SingleOrDefaultAsync(ct)
                ?? throw new AppException(ErrorCodes.NotFound, "Booking not found.");
            (sessionId, done) = (found.StripeSessionId, found.Done);
        }

        // Nothing to ask: no session yet, or nothing can change any more.
        if (done || sessionId is null)
            return;

        var result = await process.HandleAsync(sessionId, ct);
        if (result.Outcome == ProcessOutcome.Unavailable)
            throw new AppException(ErrorCodes.PaymentUnavailable, "Payment is not available right now. Please try again later.");
    }
}
