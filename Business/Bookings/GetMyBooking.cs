using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Images;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Contract = Common.Contracts.Bookings;

namespace Business.Bookings;

/// <summary>The result of E14: one booking of the caller as <see cref="Contract.MyBooking"/>. Someone else's is <c>not_found</c>.</summary>
public sealed class GetMyBooking(IDbContextFactory<CoreDbContext> contexts, IImageStore images, TimeProvider time)
{
    public async Task<Contract.MyBooking> HandleAsync(Actor actor, int bookingId, CancellationToken ct)
    {
        actor.RequireRole(AppRoles.User, AppRoles.Developer);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var row = await db.Bookings.AsNoTracking().Where(b => b.Id == bookingId && b.UserId == actor.UserId).Project(db.Reviews.AsNoTracking())
            .SingleOrDefaultAsync(ct)
            ?? throw new AppException(ErrorCodes.NotFound, "Booking not found.");
        return row.ToMyBooking(time.GetUtcNow().UtcDateTime, images);
    }
}
