using System;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Bookings;

/// <summary>Confirmed to CheckedIn by an Admin, from the arrival date in the hotel's own time zone (FR-10, HT-03).</summary>
public sealed class CheckInBooking(IDbContextFactory<CoreDbContext> contexts, TimeProvider time)
{
    public Task HandleAsync(Actor actor, int bookingId, string version, CancellationToken ct)
    {
        actor.RequireRole(AppRoles.Admin);
        return BookingChange.RunAsync(contexts, time, bookingId, null, version, BookingRules.CanCheckIn,
            (_, booking, now) => BookingRules.CheckIn(booking, now, ChangedBy.Person(actor)), ct);
    }
}
