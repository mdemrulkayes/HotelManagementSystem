using System;
using System.Collections.Generic;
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
using Microsoft.Extensions.Logging;

namespace Business.Rooms;

/// <summary>
/// Rooms for the admin site. A save is one <c>SaveChanges</c>: the room, its amenities and its photo rows commit
/// together or not at all, so a failed save changes nothing and can be sent again. Uploaded files already exist when it
/// runs; files it removes are deleted only after it commits.
/// </summary>
public sealed class RoomAdminService(IDbContextFactory<CoreDbContext> contexts, RoomLock locks, IImageStore images,
    TimeProvider time, ILogger<RoomAdminService> logger) : IRoomAdminService
{
    public const int PageSize = 25;
    public const int MaxImages = 20;
    public const int NameMaxLength = 200;
    public const int DetailsMaxLength = 4000;

    // decimal(18,2) holds less than this.
    private const decimal MoneyLimit = 10_000_000_000_000_000m;

    public async Task<PagedResult<RoomRow>> ListAsync(Actor a, RoomListQuery q, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin, AppRoles.Developer);
        if (q.Page < 1)
            throw FieldErrors.One("page", "The page must be 1 or more.");

        await using var db = await contexts.CreateDbContextAsync(ct);
        var rooms = db.HotelRooms.AsNoTracking().Where(r => !r.IsDeleted);
        if (q.HotelId is { } hotelId)
            rooms = rooms.Where(r => r.HotelId == hotelId);
        if (q.IsActive is { } active)
            rooms = rooms.Where(r => r.IsActive == active);

        var ordered = (q.Sort, q.Descending) switch
        {
            (RoomSort.Hotel, false) => rooms.OrderBy(r => r.Hotel!.Name).ThenBy(r => r.Name),
            (RoomSort.Hotel, true) => rooms.OrderByDescending(r => r.Hotel!.Name).ThenBy(r => r.Name),
            (RoomSort.Rate, false) => rooms.OrderBy(r => r.RegularRate).ThenBy(r => r.Name),
            (RoomSort.Rate, true) => rooms.OrderByDescending(r => r.RegularRate).ThenBy(r => r.Name),
            (_, true) => rooms.OrderByDescending(r => r.Name),
            _ => rooms.OrderBy(r => r.Name),
        };

        var total = await rooms.CountAsync(ct);
        var page = await ordered.ThenBy(r => r.Id).Skip(Paging.Skip(q.Page, PageSize)).Take(PageSize)
            .Select(r => new
            {
                r.Id, r.Name, r.HotelId, HotelName = r.Hotel!.Name, TypeName = r.RoomType!.Name,
                Amenities = r.RoomAmenities.Select(x => x.Amenity!.Name).OrderBy(n => n).ToList(),
                r.Occupancy, r.RegularRate, r.SqrFt, r.IsActive, r.CreatedDate,
                CreatedBy = db.Users.Where(u => u.Id == r.CreatedBy).Select(u => u.Name).FirstOrDefault(),
                r.RowVersion,
                Image = r.HotelRoomImages.Where(i => i.FileName != null).OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
                    .Select(i => i.FileName).FirstOrDefault(),
            }).ToListAsync(ct);

        var items = page.Select(r => new RoomRow(r.Id, r.Image is null ? null : images.UrlFor(r.Image), r.Name,
            r.HotelId, r.HotelName, r.TypeName, r.Amenities, r.Occupancy, r.RegularRate, r.SqrFt, r.IsActive,
            DateTime.SpecifyKind(r.CreatedDate, DateTimeKind.Utc), r.CreatedBy, RowVersions.Encode(r.RowVersion)))
            .ToList();
        return new PagedResult<RoomRow>(items, q.Page, PageSize, total);
    }

    public async Task<RoomEdit> GetAsync(Actor a, int id, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin, AppRoles.Developer);
        await using var db = await contexts.CreateDbContextAsync(ct);

        var room = await db.HotelRooms.AsNoTracking().Where(r => r.Id == id && !r.IsDeleted).Select(r => new
        {
            r.Id, r.HotelId, r.Name, r.RoomTypeId,
            AmenityIds = r.RoomAmenities.Select(x => x.AmenityId).OrderBy(x => x).ToList(),
            r.Occupancy, r.RegularRate, r.SqrFt, r.Details,
            Files = r.HotelRoomImages.Where(i => i.FileName != null).OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
                .Select(i => i.FileName!).ToList(),
            r.RowVersion,
        }).SingleOrDefaultAsync(ct) ?? throw NotFound();

        // Bookings still use the old table; slice 4 renames it and this line follows.
        var hasBookings = await db.RoomOrderDetails.AnyAsync(o => o.RoomId == id, ct);
        return new RoomEdit(room.Id, room.HotelId, room.Name, room.RoomTypeId, room.AmenityIds, room.Occupancy,
            room.RegularRate, room.SqrFt, room.Details,
            room.Files.Select(f => new RoomImage(f, images.UrlFor(f))).ToList(), hasBookings,
            RowVersions.Encode(room.RowVersion));
    }

    public async Task<int> SaveAsync(Actor a, int? id, RoomInput input, string? version, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin, AppRoles.Developer);
        ArgumentNullException.ThrowIfNull(input);

        Saved saved;
        if (id is { } roomId && await HotelOfAsync(roomId, ct) is { } current && current != input.HotelId)
        {
            // Moving to another hotel must not race a checkout, so it waits for the same room lock. The person's own
            // stale version is reported, not retried.
            saved = await locks.RunAsync(roomId,
                (locked, token) => SaveCoreAsync(locked.Db, a, id, input, version, locked.NowUtc, token), ct,
                attempts: 1);
        }
        else
        {
            await using var db = await contexts.CreateDbContextAsync(ct);
            saved = await SaveCoreAsync(db, a, id, input, version, time.GetUtcNow().UtcDateTime, ct);
        }

        await DeleteFilesAsync(saved.RemovedFiles, ct);
        return saved.RoomId;
    }

    public async Task SetActiveAsync(Actor a, int id, bool active, string version, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin, AppRoles.Developer);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var room = await db.HotelRooms.SingleOrDefaultAsync(r => r.Id == id && !r.IsDeleted, ct) ?? throw NotFound();
        db.Entry(room).Property(r => r.RowVersion).OriginalValue = RowVersions.Decode(version);

        room.IsActive = active;
        room.UpdatedBy = a.UserId;
        room.UpdatedDate = time.GetUtcNow().UtcDateTime;
        await SaveChangesAsync(db, ct);
    }

    public async Task DeleteAsync(Actor a, int id, string version, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin, AppRoles.Developer);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var room = await db.HotelRooms.SingleOrDefaultAsync(r => r.Id == id && !r.IsDeleted, ct) ?? throw NotFound();
        db.Entry(room).Property(r => r.RowVersion).OriginalValue = RowVersions.Decode(version);

        // Kept as a row, with its bookings and photos; the name is free again because the unique index skips deleted rooms.
        room.IsDeleted = true;
        room.DeletedBy = a.UserId;
        room.DeletedDate = time.GetUtcNow().UtcDateTime;
        await SaveChangesAsync(db, ct);
    }

    private sealed record Saved(int RoomId, IReadOnlyList<string> RemovedFiles);

    private async Task<int?> HotelOfAsync(int roomId, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.HotelRooms.AsNoTracking().Where(r => r.Id == roomId && !r.IsDeleted)
            .Select(r => (int?)r.HotelId).SingleOrDefaultAsync(ct);
    }

    private async Task<Saved> SaveCoreAsync(CoreDbContext db, Actor a, int? id, RoomInput input, string? version,
        DateTime now, CancellationToken ct)
    {
        HotelRoom? room = null;
        if (id is not null)
        {
            room = await db.HotelRooms.Include(r => r.HotelRoomImages).Include(r => r.RoomAmenities)
                .SingleOrDefaultAsync(r => r.Id == id && !r.IsDeleted, ct) ?? throw NotFound();
            db.Entry(room).Property(r => r.RowVersion).OriginalValue = RowVersions.Decode(version);
        }

        var name = (input.Name ?? "").Trim();
        var normalized = NameRules.Normalize(name);
        var amenityIds = (input.AmenityIds ?? []).Distinct().ToList();
        var files = (input.ImageFileNames ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var errors = Validate(input, name, files);
        await CheckReferencesAsync(db, input, amenityIds, errors, ct);
        await CheckImagesAsync(db, room, files, errors, ct);
        if (!string.IsNullOrEmpty(name) && name.Length <= NameMaxLength && input.HotelId > 0
            && await db.HotelRooms.AnyAsync(r => r.HotelId == input.HotelId && !r.IsDeleted
                && r.NormalizedName == normalized && r.Id != (id ?? 0), ct))
            errors.Add("name", "A room with this name already exists in this hotel.");
        errors.ThrowIfAny();

        if (room is not null && room.HotelId != input.HotelId
            && await db.RoomOrderDetails.AnyAsync(o => o.RoomId == room.Id, ct))
            throw new AppException(ErrorCodes.NotAllowed, "A room with bookings cannot move to another hotel.");

        if (room is null)
        {
            room = new HotelRoom { CreatedBy = a.UserId, CreatedDate = now };
            db.HotelRooms.Add(room);
        }
        else
        {
            room.UpdatedBy = a.UserId;
            room.UpdatedDate = now;
        }

        room.Name = name;
        room.NormalizedName = normalized;
        room.HotelId = input.HotelId;
        room.RoomTypeId = input.TypeId;
        room.Occupancy = input.Occupancy;
        room.RegularRate = input.NightlyRate;
        room.SqrFt = input.SizeSqFt;
        room.Details = input.Details.Trim();

        foreach (var amenity in room.RoomAmenities.Where(x => !amenityIds.Contains(x.AmenityId)).ToList())
            db.RoomAmenities.Remove(amenity);
        foreach (var amenityId in amenityIds.Except(room.RoomAmenities.Select(x => x.AmenityId)))
            room.RoomAmenities.Add(new RoomAmenity { AmenityId = amenityId });

        var removed = new List<string>();
        foreach (var image in room.HotelRoomImages.Where(i => i.FileName is null
            || !files.Contains(i.FileName, StringComparer.OrdinalIgnoreCase)).ToList())
        {
            if (image.FileName is not null)
                removed.Add(image.FileName);
            db.HotelRoomImages.Remove(image);
        }

        for (var order = 0; order < files.Count; order++)
        {
            var existing = room.HotelRoomImages.FirstOrDefault(
                i => string.Equals(i.FileName, files[order], StringComparison.OrdinalIgnoreCase));
            if (existing is null)
                room.HotelRoomImages.Add(new HotelRoomImage { FileName = files[order], SortOrder = order });
            else
                existing.SortOrder = order;
        }

        // One save: the room, amenities and photo rows are one transaction.
        await SaveChangesAsync(db, ct);
        return new Saved(room.Id, removed);
    }

    private static FieldErrors Validate(RoomInput input, string name, List<string> files)
    {
        var errors = new FieldErrors();
        if (name.Length == 0)
            errors.Add("name", "Enter the room name.");
        else if (name.Length > NameMaxLength)
            errors.Add("name", $"The name can have at most {NameMaxLength} characters.");

        var details = (input.Details ?? "").Trim();
        if (details.Length == 0)
            errors.Add("details", "Enter the room details.");
        else if (details.Length > DetailsMaxLength)
            errors.Add("details", $"The details can have at most {DetailsMaxLength} characters.");

        if (input.Occupancy < 1)
            errors.Add("occupancy", "Occupancy must be above 0.");
        Money(errors, "nightlyRate", input.NightlyRate, "The rate");
        Money(errors, "sizeSqFt", input.SizeSqFt, "The size");

        if (files.Count == 0)
            errors.Add("images", "Add at least one photo.");
        else if (files.Count > MaxImages)
            errors.Add("images", $"A room can have at most {MaxImages} photos.");
        return errors;
    }

    private static void Money(FieldErrors errors, string field, decimal value, string label)
    {
        if (value <= 0)
            errors.Add(field, $"{label} must be above 0.");
        else if (value >= MoneyLimit)
            errors.Add(field, $"{label} is too large.");
        else if (decimal.Round(value, 2) != value)
            errors.Add(field, $"{label} can have at most 2 decimals.");
    }

    private static async Task CheckReferencesAsync(CoreDbContext db, RoomInput input, List<int> amenityIds,
        FieldErrors errors, CancellationToken ct)
    {
        if (!await db.Hotels.AnyAsync(h => h.Id == input.HotelId, ct))
            errors.Add("hotelId", "Choose a hotel.");
        if (!await db.RoomTypes.AnyAsync(t => t.Id == input.TypeId, ct))
            errors.Add("typeId", "Choose a room type.");
        if (amenityIds.Count > 0 && await db.Amenities.CountAsync(x => amenityIds.Contains(x.Id), ct) != amenityIds.Count)
            errors.Add("amenityIds", "An amenity was not found.");
    }

    /// <summary>A name must be a photo this room already has, or an uploaded file that no other room uses.</summary>
    private async Task CheckImagesAsync(CoreDbContext db, HotelRoom? room, List<string> files, FieldErrors errors,
        CancellationToken ct)
    {
        if (files.Count == 0 || files.Count > MaxImages)
            return;

        var kept = room?.HotelRoomImages.Select(i => i.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var added = files.Where(f => !kept.Contains(f)).ToList();
        var roomId = room?.Id ?? 0;
        var taken = added.Count == 0
            ? []
            : (await db.HotelRoomImages.Where(i => i.RoomId != roomId && i.FileName != null && added.Contains(i.FileName))
                .Select(i => i.FileName!).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (added.Any(f => !images.Exists(f) || taken.Contains(f)))
            errors.Add("images", "A photo was not found. Upload it again.");
    }

    private async Task SaveChangesAsync(CoreDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw RowVersions.Changed("room");
        }
        catch (DbUpdateException exception) when (RowVersions.IsDuplicate(exception))
        {
            // A parallel save took the name between the check and the write; the unique index decided.
            throw FieldErrors.One("name", "A room with this name already exists in this hotel.");
        }
    }

    private async Task DeleteFilesAsync(IReadOnlyList<string> files, CancellationToken ct)
    {
        if (files.Count == 0)
            return;

        try
        {
            await images.DeleteIfUnusedAsync(files, ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The room is saved; a leftover file is removed by the clean-up at the next start.
            logger.LogWarning(exception, "Photo files of a saved room could not be deleted");
        }
    }

    private static AppException NotFound() => new(ErrorCodes.NotFound, "Room not found.");
}
