using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Images;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Rooms;

/// <summary>E6: one room for a signed-in guest. A deleted or inactive room or hotel is not found.</summary>
public sealed class GetRoom(IDbContextFactory<CoreDbContext> contexts, HotelClock clock, IImageStore images)
{
    public async Task<RoomDetails> HandleAsync(Actor actor, int roomId, CancellationToken ct)
    {
        actor.RequireRole(AppRoles.User, AppRoles.Developer);
        await using var db = await contexts.CreateDbContextAsync(ct);

        var room = await db.HotelRooms.AsNoTracking()
            .Where(r => r.Id == roomId && r.IsActive && !r.IsDeleted && r.Hotel!.IsActive)
            .Select(r => new
            {
                r.Id, r.Name, r.HotelId, HotelName = r.Hotel!.Name, r.Hotel.Address, r.Hotel.TimeZoneId,
                TypeName = r.RoomType!.Name,
                Amenities = r.RoomAmenities.Select(a => a.Amenity!.Name).OrderBy(n => n).ToList(),
                r.Details, r.SqrFt, r.Occupancy, r.RegularRate,
                Files = r.HotelRoomImages.Where(i => i.FileName != null).OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
                    .Select(i => i.FileName!).ToList(),
            }).SingleOrDefaultAsync(ct)
            ?? throw new AppException(ErrorCodes.NotFound, "Room not found.");

        var rating = await db.Reviews.AsNoTracking().Where(v => v.RoomId == roomId && !v.IsHidden)
            .GroupBy(_ => 1).Select(g => new { Count = g.Count(), Sum = g.Sum(v => (long)v.Stars) }).SingleOrDefaultAsync(ct);

        return new RoomDetails(room.Id, room.Name, room.HotelId, room.HotelName, room.Address,
            clock.Today(room.TimeZoneId), room.TypeName, room.Amenities, room.Details, room.SqrFt, room.Occupancy,
            room.RegularRate, room.Files.Select(images.UrlFor).ToList(),
            Rating.Average(rating?.Count ?? 0, rating?.Sum ?? 0), rating?.Count ?? 0);
    }
}
