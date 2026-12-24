using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Catalog;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Catalog;

public sealed class HotelAdminService(IDbContextFactory<CoreDbContext> contexts) : IHotelAdminService
{
    public async Task<IReadOnlyList<LookupItem>> ListOptionsAsync(Actor a, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin, AppRoles.Developer);
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Hotels.AsNoTracking().OrderBy(h => h.Name).ThenBy(h => h.Id)
            .Select(h => new LookupItem(h.Id, h.Name)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<HotelRow>> ListAsync(Actor a, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await ReadAsync(db.Hotels.OrderBy(h => h.Name).ThenBy(h => h.Id), ct);
    }

    public async Task<HotelRow> GetAsync(Actor a, int id, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin);
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await RowAsync(db, id, ct);
    }

    public async Task<HotelRow> SaveAsync(Actor a, int? id, HotelInput input, string? version, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin);
        var errors = Validate(input);
        errors.ThrowIfAny();

        var name = input.Name.Trim();
        var normalized = NameRules.Normalize(name);
        await using var db = await contexts.CreateDbContextAsync(ct);

        Hotel hotel;
        if (id is null)
        {
            hotel = new Hotel();
            db.Hotels.Add(hotel);
        }
        else
        {
            hotel = await db.Hotels.SingleOrDefaultAsync(h => h.Id == id, ct)
                ?? throw new AppException(ErrorCodes.NotFound, "Hotel not found.");
            db.Entry(hotel).Property(h => h.RowVersion).OriginalValue = RowVersions.Decode(version);
        }

        if (await db.Hotels.AnyAsync(h => h.NormalizedName == normalized && h.Id != hotel.Id, ct))
            throw Duplicate();

        hotel.Name = name;
        hotel.NormalizedName = normalized;
        hotel.Address = input.Address.Trim();
        hotel.TimeZoneId = input.TimeZone;
        hotel.TaxPercent = input.TaxPercent;
        hotel.CancellationWindowDays = input.CancellationWindowDays;
        hotel.IsActive = input.IsActive;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw RowVersions.Changed("hotel");
        }
        catch (DbUpdateException exception) when (RowVersions.IsDuplicate(exception))
        {
            // A parallel request took the name between the check and the save; the unique index decided.
            throw Duplicate();
        }

        return await RowAsync(db, hotel.Id, ct);
    }

    public IReadOnlyList<TimeZoneOption> TimeZones() => TimeZoneCatalog.All
        .Select(z => new TimeZoneOption(z.Id, $"{z.Id} (UTC{Offset(z.Offset)})")).ToList();

    private static string Offset(TimeSpan offset) =>
        (offset < TimeSpan.Zero ? "-" : "+") + offset.Duration().ToString(@"hh\:mm", CultureInfo.InvariantCulture);

    private static AppException Duplicate() => FieldErrors.One("name", "A hotel with this name already exists.");

    private static FieldErrors Validate(HotelInput input)
    {
        var errors = new FieldErrors();
        if (string.IsNullOrWhiteSpace(input.Name))
            errors.Add("name", "Enter the hotel name.");
        else if (input.Name.Trim().Length > Hotel.NameMaxLength)
            errors.Add("name", $"The name can have at most {Hotel.NameMaxLength} characters.");

        if (string.IsNullOrWhiteSpace(input.Address))
            errors.Add("address", "Enter the address.");
        else if (input.Address.Trim().Length > Hotel.AddressMaxLength)
            errors.Add("address", $"The address can have at most {Hotel.AddressMaxLength} characters.");

        if (!TimeZoneCatalog.IsKnown(input.TimeZone))
            errors.Add("timeZone", "Choose a time zone from the list.");

        if (input.TaxPercent is < 0 or > 100)
            errors.Add("taxPercent", "The tax must be between 0 and 100.");
        else if (decimal.Round(input.TaxPercent, 2) != input.TaxPercent)
            errors.Add("taxPercent", "The tax can have at most 2 decimals.");

        if (input.CancellationWindowDays is < 0 or > 365)
            errors.Add("cancellationWindowDays", "The cancellation window must be between 0 and 365 days.");

        return errors;
    }

    private static async Task<List<HotelRow>> ReadAsync(IQueryable<Hotel> hotels, CancellationToken ct)
    {
        // The version is read as bytes and encoded here: a projection cannot call Convert.
        var found = await hotels.AsNoTracking().Select(h => new
        {
            Row = new HotelRow(h.Id, h.Name, h.Address, h.TimeZoneId, h.TaxPercent, h.CancellationWindowDays,
                h.IsActive, h.Rooms.Count(r => !r.IsDeleted), ""),
            h.RowVersion,
        }).ToListAsync(ct);
        return found.Select(f => f.Row with { Version = RowVersions.Encode(f.RowVersion) }).ToList();
    }

    private static async Task<HotelRow> RowAsync(CoreDbContext db, int id, CancellationToken ct) =>
        (await ReadAsync(db.Hotels.Where(h => h.Id == id), ct)).SingleOrDefault()
        ?? throw new AppException(ErrorCodes.NotFound, "Hotel not found.");
}
