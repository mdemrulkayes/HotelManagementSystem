using System;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Bookings;

/// <summary>
/// An Admin's retry of a Failed refund: the refund goes back to Pending for the worker. No payment provider is called
/// here; money cannot leave twice because the worker reads the provider first and uses a new idempotency attempt (6.6).
/// </summary>
public sealed class RetryRefund(IDbContextFactory<CoreDbContext> contexts, TimeProvider time)
{
    public Task HandleAsync(Actor actor, int bookingId, string version, CancellationToken ct)
    {
        actor.RequireRole(AppRoles.Admin);
        return BookingChange.RunAsync(contexts, time, bookingId, null, version, (booking, _) => BookingRules.CanRetryRefund(booking),
            (_, booking, now) => BookingRules.RetryRefund(booking, now, ChangedBy.Person(actor)), ct);
    }
}
