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

/// <summary>E10: the caller's own bookings, newest first, 20 a page (S1-01).</summary>
public sealed class ListMyBookings(IDbContextFactory<CoreDbContext> contexts, IImageStore images, TimeProvider time)
{
    public const int PageSize = 20;

    public async Task<PagedResult<Contract.MyBooking>> HandleAsync(Actor actor, int page, CancellationToken ct)
    {
        actor.RequireRole(AppRoles.User, AppRoles.Developer);
        if (page < 1)
            throw FieldErrors.One("page", "The page must be 1 or more.");

        await using var db = await contexts.CreateDbContextAsync(ct);
        var mine = db.Bookings.AsNoTracking().Where(b => b.UserId == actor.UserId);
        var total = await mine.CountAsync(ct);
        var rows = await mine.OrderByDescending(b => b.Id).Skip(Paging.Skip(page, PageSize)).Take(PageSize).Project(db.Reviews.AsNoTracking())
            .ToListAsync(ct);

        var now = time.GetUtcNow().UtcDateTime;
        return new PagedResult<Contract.MyBooking>(rows.Select(r => r.ToMyBooking(now, images)).ToList(), page, PageSize, total);
    }
}
