using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Catalog;

/// <summary>Room types and amenities, which behave alike: a name, unique ignoring case, deletable only when unused.</summary>
public sealed class CatalogAdminService(IDbContextFactory<CoreDbContext> contexts) : ICatalogAdminService
{
    public async Task<IReadOnlyList<CatalogRow>> ListAsync(Actor a, CatalogKind kind, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin, AppRoles.Developer);
        await using var db = await contexts.CreateDbContextAsync(ct);
        return kind == CatalogKind.RoomType
            ? await db.RoomTypes.AsNoTracking().OrderBy(t => t.Name).ThenBy(t => t.Id)
                .Select(t => new CatalogRow(t.Id, t.Name, t.Rooms.Count)).ToListAsync(ct)
            : await db.Amenities.AsNoTracking().OrderBy(t => t.Name).ThenBy(t => t.Id)
                .Select(t => new CatalogRow(t.Id, t.Name, t.RoomAmenities.Count)).ToListAsync(ct);
    }

    public async Task<CatalogRow> SaveAsync(Actor a, CatalogKind kind, int? id, string name, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin);
        var max = kind == CatalogKind.RoomType ? RoomType.NameMaxLength : Amenity.NameMaxLength;
        var what = kind == CatalogKind.RoomType ? "room type" : "amenity";
        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length == 0)
            throw FieldErrors.One("name", "Enter a name.");
        if (trimmed.Length > max)
            throw FieldErrors.One("name", $"The name can have at most {max} characters.");

        var normalized = NameRules.Normalize(trimmed);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var taken = kind == CatalogKind.RoomType
            ? await db.RoomTypes.AnyAsync(t => t.NormalizedName == normalized && t.Id != id, ct)
            : await db.Amenities.AnyAsync(t => t.NormalizedName == normalized && t.Id != id, ct);
        if (taken)
            throw Duplicate(what);

        int savedId;
        if (kind == CatalogKind.RoomType)
        {
            var type = id is null ? db.RoomTypes.Add(new RoomType()).Entity : await db.RoomTypes.FindAsync([id], ct)
                ?? throw NotFound(what);
            type.Name = trimmed;
            type.NormalizedName = normalized;
            await SaveAsync(db, what, ct);
            savedId = type.Id;
        }
        else
        {
            var amenity = id is null ? db.Amenities.Add(new Amenity()).Entity : await db.Amenities.FindAsync([id], ct)
                ?? throw NotFound(what);
            amenity.Name = trimmed;
            amenity.NormalizedName = normalized;
            await SaveAsync(db, what, ct);
            savedId = amenity.Id;
        }

        return (await ListAsync(a, kind, ct)).Single(r => r.Id == savedId);
    }

    public async Task DeleteAsync(Actor a, CatalogKind kind, int id, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin);
        var what = kind == CatalogKind.RoomType ? "room type" : "amenity";
        await using var db = await contexts.CreateDbContextAsync(ct);

        // Rooms that were deleted still refer to it and the database refuses, so they count as use too.
        if (kind == CatalogKind.RoomType)
        {
            var type = await db.RoomTypes.FindAsync([id], ct) ?? throw NotFound(what);
            if (await db.HotelRooms.AnyAsync(r => r.RoomTypeId == id, ct))
                throw InUse(what);
            db.RoomTypes.Remove(type);
        }
        else
        {
            var amenity = await db.Amenities.FindAsync([id], ct) ?? throw NotFound(what);
            if (await db.RoomAmenities.AnyAsync(r => r.AmenityId == id, ct))
                throw InUse(what);
            db.Amenities.Remove(amenity);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw NotFound(what);
        }
        catch (DbUpdateException exception) when (RowVersions.IsStillReferenced(exception))
        {
            // A room took it between the check and the delete.
            throw InUse(what);
        }
    }

    private static async Task SaveAsync(CoreDbContext db, string what, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (RowVersions.IsDuplicate(exception))
        {
            throw Duplicate(what);
        }
    }

    private static AppException Duplicate(string what) =>
        FieldErrors.One("name", $"{(what == "amenity" ? "An" : "A")} {what} with this name already exists.");

    private static AppException InUse(string what) =>
        new(ErrorCodes.NotAllowed, $"This {what} is used by rooms and cannot be deleted.");

    private static AppException NotFound(string what) =>
        new(ErrorCodes.NotFound, $"The {what} was not found.");
}
