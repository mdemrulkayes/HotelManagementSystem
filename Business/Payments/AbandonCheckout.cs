using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Business.Payments;

/// <summary>
/// E13: the guest left the payment page (architecture 6.4). The session is expired at the provider first. If it turns
/// out paid, <see cref="ProcessSession"/> decides; otherwise the booking becomes Expired. With the provider
/// unreachable it still becomes Expired and the hold worker settles the session later. The response is read by the controller.
/// </summary>
public sealed class AbandonCheckout(
    IPaymentGateway gateway,
    IDbContextFactory<CoreDbContext> contexts,
    ProcessSession process,
    ReleaseHold release,
    ILogger<AbandonCheckout> logger)
{
    public async Task HandleAsync(Actor actor, int bookingId, CancellationToken ct)
    {
        actor.RequireRole(AppRoles.User, AppRoles.Developer);
        var stored = await ReadAsync(actor, bookingId, ct);
        if (stored.Status is not (BookingStatus.Pending or BookingStatus.Expired) || stored.Done)
            return;

        var closed = false;
        if (stored.SessionId is { } sessionId)
        {
            var expiry = await gateway.ExpireSessionAsync(sessionId, ct);
            switch (expiry.Kind)
            {
                case SessionExpiryKind.Expired:
                case SessionExpiryKind.NotFound:
                    closed = true;
                    break;
                case SessionExpiryKind.NotOpen:
                    // Complete or already expired: the provider says which.
                    var result = await process.HandleAsync(sessionId, ct);
                    if (result.PaymentHandled)
                        return;
                    closed = result.Outcome == ProcessOutcome.NotFound
                        || (result.Outcome == ProcessOutcome.NotPaid && result.State == SessionState.Expired);
                    break;
                default:
                    logger.LogWarning("Booking {BookingId} abandoned while the payment provider could not be reached", bookingId);
                    break;
            }
        }

        await release.RunAsync(bookingId, stored.RoomId, stored.SessionId, closed, onlyLapsed: false,
            noSessionGraceOver: false, ChangedBy.Person(actor), ct);
    }

    private sealed record Stored(int RoomId, BookingStatus Status, string? SessionId, bool Done);

    private async Task<Stored> ReadAsync(Actor actor, int bookingId, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Bookings.AsNoTracking().Where(b => b.Id == bookingId && b.UserId == actor.UserId)
            .Select(b => new Stored(b.RoomId, b.Status, b.StripeSessionId,
                b.PaymentReceivedUtc != null || b.PaymentSettledUtc != null || b.LegacyIsPaid != null))
            .SingleOrDefaultAsync(ct)
            ?? throw new AppException(ErrorCodes.NotFound, "Booking not found.");
    }
}
