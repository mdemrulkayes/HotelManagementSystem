using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Reviews;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Reviews;

/// <summary>
/// E8: the visible reviews of a room, newest first, 10 a page, for anyone. A hidden review is neither listed nor
/// counted. Only the first name leaves; the guest's account, email and surname are never read.
/// </summary>
public sealed class ListRoomReviews(IDbContextFactory<CoreDbContext> contexts)
{
    public const int PageSize = 10;

    public async Task<RoomReviews> HandleAsync(int roomId, int page, CancellationToken ct)
    {
        if (page < 1)
            throw FieldErrors.One("page", "The page must be 1 or more.");

        await using var db = await contexts.CreateDbContextAsync(ct);
        var roomName = await db.HotelRooms.AsNoTracking()
            .Where(r => r.Id == roomId && r.IsActive && !r.IsDeleted && r.Hotel!.IsActive)
            .Select(r => r.Name).SingleOrDefaultAsync(ct)
            ?? throw new AppException(ErrorCodes.NotFound, "Room not found.");

        var visible = db.Reviews.AsNoTracking().Where(r => r.RoomId == roomId && !r.IsHidden);
        var totals = await visible.GroupBy(_ => 1).Select(g => new { Count = g.Count(), Sum = g.Sum(r => (long)r.Stars) })
            .SingleOrDefaultAsync(ct);
        var count = totals?.Count ?? 0;

        var rows = await visible.OrderByDescending(r => r.CreatedUtc).ThenByDescending(r => r.Id)
            .Skip(Paging.Skip(page, PageSize)).Take(PageSize)
            .Select(r => new { r.Id, r.FirstName, r.Stars, r.Text, r.CreatedUtc }).ToListAsync(ct);
        var items = rows.Select(r => new ReviewItem(r.Id, r.FirstName, r.Stars, r.Text,
            System.DateTime.SpecifyKind(r.CreatedUtc, System.DateTimeKind.Utc))).ToList();

        return new RoomReviews(roomName, Rating.Average(count, totals?.Sum ?? 0), count,
            new PagedResult<ReviewItem>(items, page, PageSize, count));
    }
}
