using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Reviews;

public sealed class ReviewAdminService(IDbContextFactory<CoreDbContext> contexts) : IReviewAdminService
{
    public const int PageSize = 25;

    public async Task<PagedResult<ReviewRow>> ListAsync(Actor a, int? hotelId, bool? hidden, int page, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin);
        if (page < 1)
            throw FieldErrors.One("page", "The page must be 1 or more.");

        await using var db = await contexts.CreateDbContextAsync(ct);
        var reviews = db.Reviews.AsNoTracking().AsQueryable();
        if (hotelId is { } hotel)
            reviews = reviews.Where(r => r.Room!.HotelId == hotel);
        if (hidden is { } isHidden)
            reviews = reviews.Where(r => r.IsHidden == isHidden);

        var total = await reviews.CountAsync(ct);
        var rows = await reviews.OrderByDescending(r => r.CreatedUtc).ThenByDescending(r => r.Id)
            .Skip(Paging.Skip(page, PageSize)).Take(PageSize)
            .Select(r => new
            {
                r.Id, r.CreatedUtc, HotelName = r.Room!.Hotel!.Name, RoomName = r.Room.Name, r.FirstName, r.Stars,
                r.Text, r.IsHidden,
            }).ToListAsync(ct);

        return new PagedResult<ReviewRow>(rows.Select(r => new ReviewRow(r.Id,
            DateTime.SpecifyKind(r.CreatedUtc, DateTimeKind.Utc), r.HotelName, r.RoomName, r.FirstName, r.Stars, r.Text,
            r.IsHidden)).ToList(), page, PageSize, total);
    }

    public async Task SetHiddenAsync(Actor a, int id, bool hidden, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync(ct);
        // One statement, so two admins acting at once cannot lose either change; the last one wins.
        var changed = await db.Reviews.Where(r => r.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.IsHidden, hidden)
                .SetProperty(r => r.HiddenByUserId, hidden ? a.UserId : null), ct);
        if (changed == 0)
            throw new AppException(ErrorCodes.NotFound, "Review not found.");
    }
}
