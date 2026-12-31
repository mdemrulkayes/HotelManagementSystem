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

/// <summary>
/// Pays a Pending refund back, exactly as architecture 6.6 says (system use case, no actor). The provider is always read
/// first and never called inside a database transaction; the result is saved against the row version the work started
/// from, so two workers at once cannot both apply it. Money cannot leave twice: step 3 counts every refund the provider
/// knows, the idempotency key <c>hms-refund-{BookingId}-{RefundAttempt}</c> removes duplicates, and the provider refuses
/// to refund more than remains.
/// </summary>
public sealed class ProcessRefund(
    IPaymentGateway gateway,
    IDbContextFactory<CoreDbContext> contexts,
    TimeProvider time,
    ILogger<ProcessRefund> logger)
{
    /// <summary>Waits after an unreachable provider, then the refund fails (step 5).</summary>
    public static readonly TimeSpan[] UnreachableDelays =
        [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)];

    private const string NoPaymentText = "No payment found at Stripe";
    private const string UnreachableText = "Stripe could not be reached";
    private const string MismatchText = "The payment at Stripe does not match this booking. An Admin must check it.";
    private const string UsedText = "The payment at Stripe belongs to another booking. An Admin must check it.";

    /// <summary>
    /// How long to wait before reading a refund that is still on its way: 1 minute, then 10 minutes, then hourly, counted
    /// by the time since the refund was started (the history row), so the schedule survives restarts.
    /// </summary>
    public static TimeSpan PollDelay(TimeSpan sinceStarted) =>
        sinceStarted < TimeSpan.FromSeconds(30) ? TimeSpan.FromMinutes(1)
        : sinceStarted < TimeSpan.FromMinutes(5) ? TimeSpan.FromMinutes(10)
        : TimeSpan.FromHours(1);

    private enum Kind { Refunded, Failed, Keep, Unreachable }

    private sealed record Decision(Kind Kind, string? RefundId = null, string? Reason = null, string? IntentId = null,
        bool Review = false);

    private sealed record Snap(int Id, int RoomId, RefundState State, string? RefundId, int Attempt, int Tries, string? IntentId,
        string? SessionId, decimal Total, DateTime? NextTry, DateTime? StartedUtc, byte[] RowVersion);

    /// <summary>Ids of bookings whose refund is due, after <paramref name="afterId"/>, lowest id first.</summary>
    public async Task<IReadOnlyList<int>> DueAsync(int afterId, int take, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Bookings.AsNoTracking()
            .Where(b => b.Id > afterId && b.RefundState == RefundState.Pending
                && (b.RefundNextTryUtc == null || b.RefundNextTryUtc <= now))
            .OrderBy(b => b.Id).Select(b => b.Id).Take(take).ToListAsync(ct);
    }

    public async Task<RefundOutcome> HandleAsync(int bookingId, CancellationToken ct)
    {
        // A lost race (another worker saved first, or the booking changed) starts again from the provider's state.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var snap = await ReadAsync(bookingId, ct);
            var now = time.GetUtcNow().UtcDateTime;
            if (snap is null || snap.State != RefundState.Pending || snap.NextTry > now)
                return RefundOutcome.NotDue;

            var decision = await EvaluateAsync(snap, ct);
            var (stale, outcome) = await ApplyAsync(snap, decision, ct);
            if (!stale)
            {
                logger.LogInformation("Refund of booking {BookingId} handled: {Outcome}", bookingId, outcome);
                return outcome;
            }
        }

        return RefundOutcome.NotDue;
    }

    private async Task<Snap?> ReadAsync(int bookingId, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Bookings.AsNoTracking().Where(b => b.Id == bookingId)
            .Select(b => new Snap(b.Id, b.RoomId, b.RefundState, b.RefundId, b.RefundAttempt, b.RefundTries, b.PaymentIntentId,
                b.StripeSessionId, b.Total, b.RefundNextTryUtc,
                b.StatusChanges.Where(c => c.RefundState == RefundState.Pending).Max(c => (DateTime?)c.AtUtc), b.RowVersion))
            .SingleOrDefaultAsync(ct);
    }

    private async Task<Decision> EvaluateAsync(Snap s, CancellationToken ct)
    {
        // Step 1: a refund already asked for is followed, never repeated.
        if (s.RefundId is { } known)
        {
            var lookup = await gateway.GetRefundAsync(known, ct);
            if (lookup.Kind == ProviderLookupKind.Unavailable)
                return new Decision(Kind.Unreachable);
            if (lookup is { Kind: ProviderLookupKind.Found, Refund: { } refund })
            {
                if (refund.Status is RefundStatus.Pending or RefundStatus.RequiresAction)
                    return new Decision(Kind.Keep, refund.Id);
                if (refund.Status is RefundStatus.Failed or RefundStatus.Canceled)
                    return new Decision(Kind.Failed, Reason: FailureText(refund));
                // Succeeded: step 3 decides whether anything remains.
            }
            // Unknown to the provider: step 3 lists what really exists.
        }

        // Step 2: the payment. Migrated bookings have only a session id, supplied by the old browser, so it is checked.
        var intentId = s.IntentId;
        if (intentId is null)
        {
            if (s.SessionId is null)
                return new Decision(Kind.Failed, Reason: NoPaymentText);
            var session = await gateway.GetSessionAsync(s.SessionId, ct);
            if (session.Kind == SessionLookupKind.Unavailable)
                return new Decision(Kind.Unreachable);
            if (session.Session is not { Paid: true, PaymentIntentId: { Length: > 0 } fromSession } paid)
                return new Decision(Kind.Failed, Reason: NoPaymentText);
            if (paid.AmountTotalCents != BookingRules.ToCents(s.Total)
                || !string.Equals(paid.Currency, BookingRules.ProviderCurrency, StringComparison.Ordinal))
                return new Decision(Kind.Failed, Reason: MismatchText, Review: true);
            if (await UsedByAnotherAsync(fromSession, s.Id, ct))
                return new Decision(Kind.Failed, Reason: UsedText, Review: true);
            intentId = fromSession;
        }

        var payment = await gateway.GetPaymentAsync(intentId, ct);
        if (payment.Kind == ProviderLookupKind.Unavailable)
            return new Decision(Kind.Unreachable);
        if (payment.Payment is not { AmountReceivedCents: > 0 } received)
            return new Decision(Kind.Failed, Reason: NoPaymentText);
        if (!string.Equals(received.Currency, BookingRules.ProviderCurrency, StringComparison.Ordinal))
            return new Decision(Kind.Failed, Reason: MismatchText, Review: true);

        // Steps 3 and 4. "Already refunded" from the provider returns to step 3 once or twice, never forever.
        for (var round = 0; round < 3; round++)
        {
            var list = await gateway.ListRefundsAsync(intentId, ct);
            if (list.Kind != ProviderLookupKind.Found || list.Refunds is null)
                return new Decision(list.Kind == ProviderLookupKind.NotFound ? Kind.Failed : Kind.Unreachable,
                    Reason: list.Kind == ProviderLookupKind.NotFound ? NoPaymentText : null);

            var counted = list.Refunds.Where(r => r.Counts).ToList();
            var remaining = received.AmountReceivedCents - counted.Sum(r => r.AmountCents);
            if (remaining <= 0)
            {
                // Everything is refunded or on its way (this also covers refunds made in the provider's dashboard).
                var open = counted.FirstOrDefault(r => r.Status != RefundStatus.Succeeded);
                return open is null
                    ? new Decision(Kind.Refunded, counted.LastOrDefault()?.Id, IntentId: intentId)
                    : new Decision(Kind.Keep, open.Id, IntentId: intentId);
            }

            var created = await gateway.CreateRefundAsync(
                new RefundRequest(s.Id, intentId, remaining, $"hms-refund-{s.Id}-{s.Attempt}"), ct);
            switch (created.Kind)
            {
                case RefundCreationKind.AlreadyRefunded:
                    continue;
                case RefundCreationKind.Refused:
                    return new Decision(Kind.Failed, Reason: $"Stripe refused the refund: {created.Detail}");
                case RefundCreationKind.Created when created.Refund is { } refund:
                    if (refund.Status is RefundStatus.Failed or RefundStatus.Canceled)
                        return new Decision(Kind.Failed, refund.Id, FailureText(refund), intentId);
                    var othersOpen = counted.Any(r => r.Status != RefundStatus.Succeeded);
                    return refund.Status == RefundStatus.Succeeded && !othersOpen
                        ? new Decision(Kind.Refunded, refund.Id, IntentId: intentId)
                        : new Decision(Kind.Keep, refund.Id, IntentId: intentId);
                default:
                    // Unknown outcome: the refund may exist. Start again from step 1 later; step 3 will find it.
                    return new Decision(Kind.Unreachable);
            }
        }

        return new Decision(Kind.Unreachable);
    }

    private async Task<bool> UsedByAnotherAsync(string intentId, int bookingId, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Bookings.AsNoTracking().AnyAsync(b => b.PaymentIntentId == intentId && b.Id != bookingId, ct);
    }

    private static string FailureText(RefundInfo refund) => string.IsNullOrWhiteSpace(refund.FailureReason)
        ? "Stripe could not complete the refund"
        : $"Stripe could not complete the refund ({refund.FailureReason})";

    private async Task<(bool Stale, RefundOutcome Outcome)> ApplyAsync(Snap s, Decision d, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var booking = await db.Bookings.SingleOrDefaultAsync(b => b.Id == s.Id, ct);
        if (booking is null || booking.RefundState != RefundState.Pending || !booking.RowVersion.AsSpan().SequenceEqual(s.RowVersion))
            return (true, RefundOutcome.NotDue);

        var now = time.GetUtcNow().UtcDateTime;
        if (d.IntentId is not null && booking.PaymentIntentId is null)
            booking.PaymentIntentId = d.IntentId;
        if (d.Review && !booking.NeedsReview)
        {
            booking.NeedsReview = true;
            booking.ReviewNote = d.Reason;
        }

        RefundOutcome outcome;
        switch (d.Kind)
        {
            case Kind.Refunded:
                booking.RefundId = d.RefundId ?? booking.RefundId;
                booking.RefundTries = 0;
                BookingRules.MarkRefunded(booking, now, ChangedBy.System);
                outcome = RefundOutcome.Refunded;
                break;
            case Kind.Failed:
                booking.RefundId = d.RefundId ?? booking.RefundId;
                BookingRules.MarkRefundFailed(booking, d.Reason ?? "The refund failed", now, ChangedBy.System);
                outcome = RefundOutcome.Failed;
                break;
            case Kind.Keep:
                booking.RefundId = d.RefundId ?? booking.RefundId;
                booking.RefundTries = 0;
                booking.RefundNextTryUtc = now + PollDelay(now - (s.StartedUtc ?? now));
                outcome = RefundOutcome.Pending;
                break;
            default:
                if (booking.RefundTries >= UnreachableDelays.Length)
                {
                    BookingRules.MarkRefundFailed(booking, UnreachableText, now, ChangedBy.System);
                    outcome = RefundOutcome.Failed;
                }
                else
                {
                    booking.RefundNextTryUtc = now + UnreachableDelays[booking.RefundTries];
                    booking.RefundTries++;
                    outcome = RefundOutcome.Retrying;
                }

                break;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return (true, RefundOutcome.NotDue);
        }

        return (false, outcome);
    }
}
