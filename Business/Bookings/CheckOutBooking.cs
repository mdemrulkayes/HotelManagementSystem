using System;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Bookings;

/// <summary>CheckedIn to CheckedOut by an Admin.</summary>
public sealed class CheckOutBooking(IDbContextFactory<CoreDbContext> contexts, TimeProvider time)
{
    public Task HandleAsync(Actor actor, int bookingId, string version, CancellationToken ct)
    {
        actor.RequireRole(AppRoles.Admin);
        return BookingChange.RunAsync(contexts, time, bookingId, null, version, (booking, _) => BookingRules.CanCheckOut(booking),
            (_, booking, now) => BookingRules.CheckOut(booking, now, ChangedBy.Person(actor)), ct);
    }
}
