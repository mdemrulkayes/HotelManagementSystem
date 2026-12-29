using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Business.Payments;

/// <summary>What <see cref="SettleHold"/> did for one booking.</summary>
public enum SettleOutcome
{
    /// <summary>Nothing to do: settled, paid, legacy, or the hold is still live.</summary>
    NotDue,

    /// <summary>The booking is now Expired and/or settled, or a payment was found and processed.</summary>
    Settled,

    /// <summary>The provider could not give a final answer; the next round looks again.</summary>
    TryLater,
}

/// <summary>
/// Hold worker work (architecture 6.5): for a lapsed Pending booking, and for an Expired one not yet settled, closes
/// the session at the provider, processes it if it was paid, else sets Expired and settled. Without a stored session the
/// booking is settled once <c>HoldExpiresUtc + 5 min</c> has passed. Also the safety net for a lost webhook.
/// </summary>
public sealed class SettleHold(
    IPaymentGateway gateway,
    IDbContextFactory<CoreDbContext> contexts,
    ProcessSession process,
    ReleaseHold release,
    TimeProvider time,
    ILogger<SettleHold> logger)
{
    /// <summary>Ids of bookings that may need work, after <paramref name="afterId"/>, oldest id first.</summary>
    public async Task<IReadOnlyList<int>> DueAsync(int afterId, int take, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var graceOver = now - BookingRules.SessionGrace;
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Bookings.AsNoTracking()
            .Where(b => b.Id > afterId && b.PaymentSettledUtc == null && b.PaymentReceivedUtc == null && b.LegacyIsPaid == null
                && ((b.Status == BookingStatus.Pending && b.HoldExpiresUtc <= now)
                    || (b.Status == BookingStatus.Expired
                        && (b.StripeSessionId != null || b.HoldExpiresUtc == null || b.HoldExpiresUtc <= graceOver))))
            .OrderBy(b => b.Id).Select(b => b.Id).Take(take).ToListAsync(ct);
    }

    public async Task<SettleOutcome> HandleAsync(int bookingId, CancellationToken ct)
    {
        var b = await ReadAsync(bookingId, ct);
        if (b is null || b.Settled || b.Received || b.Legacy
            || b.Status is not (BookingStatus.Pending or BookingStatus.Expired))
            return SettleOutcome.NotDue;

        var now = time.GetUtcNow().UtcDateTime;
        if (b.Status == BookingStatus.Pending && !(b.HoldExpiresUtc <= now))
            return SettleOutcome.NotDue;

        if (b.SessionId is not { } sessionId)
        {
            // No session stored: one may still exist after an unknown outcome, until the grace is over.
            var graceOver = b.HoldExpiresUtc is not { } hold || now >= hold + BookingRules.SessionGrace;
            if (b.Status == BookingStatus.Expired && !graceOver)
                return SettleOutcome.NotDue;
            var done = await release.RunAsync(b.Id, b.RoomId, null, false, onlyLapsed: true, graceOver, ChangedBy.System, ct);
            return done ? SettleOutcome.Settled : SettleOutcome.NotDue;
        }

        // Provider first, outside any lock.
        var expiry = await gateway.ExpireSessionAsync(sessionId, ct);
        bool closed;
        switch (expiry.Kind)
        {
            case SessionExpiryKind.Expired:
            case SessionExpiryKind.NotFound:
                closed = true;
                break;
            case SessionExpiryKind.NotOpen:
                var result = await process.HandleAsync(sessionId, ct);
                if (result.PaymentHandled)
                    return SettleOutcome.Settled;
                if (result.Paid)
                {
                    // Paid but not trusted (wrong amount or booking): an operator must look; do not poll it forever.
                    logger.LogError("Booking {BookingId}: its paid session {SessionId} was rejected; settled for review", bookingId, sessionId);
                    closed = true;
                }
                else
                    closed = result.Outcome == ProcessOutcome.NotFound
                        || (result.Outcome == ProcessOutcome.NotPaid && result.State == SessionState.Expired);
                break;
            default:
                closed = false;
                break;
        }

        // Unpaid and still open at the provider, or unreachable: Pending stays held back from guests by its lapsed
        // hold (BookingRules.Blocks), and the next round looks again. A closed session ends here.
        if (!closed)
        {
            logger.LogWarning("Booking {BookingId}: its payment session could not be closed yet", bookingId);
            if (b.Status == BookingStatus.Pending)
                await release.RunAsync(b.Id, b.RoomId, sessionId, false, onlyLapsed: true, false, ChangedBy.System, ct);
            return SettleOutcome.TryLater;
        }

        await release.RunAsync(b.Id, b.RoomId, sessionId, true, onlyLapsed: true, false, ChangedBy.System, ct);
        return SettleOutcome.Settled;
    }

    private sealed record Row(int Id, int RoomId, BookingStatus Status, DateTime? HoldExpiresUtc, string? SessionId,
        bool Settled, bool Received, bool Legacy);

    private async Task<Row?> ReadAsync(int bookingId, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Bookings.AsNoTracking().Where(x => x.Id == bookingId)
            .Select(x => new Row(x.Id, x.RoomId, x.Status, x.HoldExpiresUtc, x.StripeSessionId,
                x.PaymentSettledUtc != null, x.PaymentReceivedUtc != null, x.LegacyIsPaid != null))
            .SingleOrDefaultAsync(ct);
    }
}
