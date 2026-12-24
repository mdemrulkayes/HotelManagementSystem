using System;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Business.Bookings;

/// <summary>
/// Cancels a Confirmed booking (E14 and the admin's cancel). The caller says which rule applies; it is never inferred
/// from the roles, so someone who is both a guest and an admin gets the owner's checks through E14. A paid booking
/// becomes Cancelled with its refund Pending in one save; the refund itself is done later by a worker, so no payment
/// provider is called here.
/// </summary>
public sealed class CancelBooking(IDbContextFactory<CoreDbContext> contexts, TimeProvider time, ILogger<CancelBooking> logger)
{
    /// <param name="version">The version the person saw, or null when none was shown (the guest's E14).</param>
    public async Task HandleAsync(Actor actor, int bookingId, CancelRule rule, string? version, CancellationToken ct)
    {
        if (rule == CancelRule.Owner)
            actor.RequireRole(AppRoles.User, AppRoles.Developer);
        else
            actor.RequireRole(AppRoles.Admin);

        // Someone else's booking is not found, never "forbidden".
        var owner = rule == CancelRule.Owner ? actor.UserId : null;
        await BookingChange.RunAsync(contexts, time, bookingId, owner, version,
            (booking, today) => BookingRules.CanCancel(booking, today, rule),
            (db, booking, now) =>
            {
                BookingRules.Cancel(booking, now, ChangedBy.Person(actor));
                WriteCancellationEmail(db, booking, now);
            }, ct);
        logger.LogInformation("Booking {BookingId} cancelled under the {Rule} rule", bookingId, rule);
    }

    /// <summary>
    /// EMAIL (EM-01): the cancellation message (kind 2, refund wording when <c>RefundState</c> is Pending) must be added
    /// here, to <paramref name="db"/>, so it commits with the cancellation. Not written yet: the table arrives with task 5.1.
    /// </summary>
    private static void WriteCancellationEmail(CoreDbContext db, Booking booking, DateTime nowUtc)
    {
    }
}
