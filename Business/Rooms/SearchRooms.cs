using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Images;
using Business.Shared;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Rooms;

/// <summary>
/// E5: rooms a guest may be offered, for anyone. In slice 3 dates are optional and do not yet remove booked rooms;
/// availability joins this use case with bookings in slice 4.
/// </summary>
public sealed class SearchRooms(IDbContextFactory<CoreDbContext> contexts, HotelClock clock, IImageStore images)
{
    public const int PageSize = 50;
    public const int MaxAmenities = 50;

    public async Task<RoomSearchResult> HandleAsync(RoomSearch search, CancellationToken ct)
    {
        var errors = new FieldErrors();
        if (search.Page < 1)
            errors.Add("page", "The page must be 1 or more.");
        if (search.Guests is < 1)
            errors.Add("guests", "Enter a number of guests above 0.");
        if (search.MaxRate is <= 0)
            errors.Add("maxRate", "Enter a maximum rate above 0.");
        var amenityIds = (search.AmenityIds ?? []).Distinct().ToList();
        if (amenityIds.Count > MaxAmenities)
            errors.Add("amenityIds", $"Choose at most {MaxAmenities} amenities.");
        if (search.CheckIn is null != search.CheckOut is null)
            errors.Add(search.CheckIn is null ? "checkIn" : "checkOut", "Enter both dates or neither.");
        else if (search.CheckIn is { } checkIn && search.CheckOut is { } checkOut && checkOut <= checkIn)
            errors.Add("checkOut", "Check-out must be after check-in.");
        errors.ThrowIfAny();

        var nights = search is { CheckIn: { } from, CheckOut: { } to } ? to.DayNumber - from.DayNumber : 1;
        await using var db = await contexts.CreateDbContextAsync(ct);

        var hotels = await db.Hotels.AsNoTracking().Where(h => h.IsActive)
            .Select(h => new { h.Id, h.TimeZoneId }).ToListAsync(ct);
        var offered = hotels.Where(h => search.HotelId is null || h.Id == search.HotelId).ToList();
        if (search.CheckIn is { } day && offered.Count > 0)
        {
            // A check-in that is already past is judged by each hotel's own date.
            var open = offered.Where(h => day >= clock.Today(h.TimeZoneId)).ToList();
            if (open.Count == 0)
                throw FieldErrors.One("checkIn", "Check-in cannot be in the past.");
            offered = open;
        }

        var hotelIds = offered.Select(h => h.Id).ToList();
        var anyRooms = await db.HotelRooms.AnyAsync(
            r => r.IsActive && !r.IsDeleted && r.Hotel!.IsActive, ct);

        var rooms = db.HotelRooms.AsNoTracking()
            .Where(r => r.IsActive && !r.IsDeleted && hotelIds.Contains(r.HotelId));
        if (search.TypeId is { } typeId)
            rooms = rooms.Where(r => r.RoomTypeId == typeId);
        if (search.Guests is { } guests)
            rooms = rooms.Where(r => r.Occupancy >= guests);
        if (search.MaxRate is { } maxRate)
            rooms = rooms.Where(r => r.RegularRate <= maxRate);
        // Every selected amenity must be present. One condition whatever their number: anyone may call this.
        if (amenityIds.Count > 0)
            rooms = rooms.Where(r => r.RoomAmenities.Count(a => amenityIds.Contains(a.AmenityId)) == amenityIds.Count);

        var total = await rooms.CountAsync(ct);
        var page = await rooms.OrderBy(r => r.RegularRate).ThenBy(r => r.Name).ThenBy(r => r.Id)
            .Skip(Paging.Skip(search.Page, PageSize)).Take(PageSize)
            .Select(r => new
            {
                r.Id, r.Name, r.HotelId, HotelName = r.Hotel!.Name, r.Hotel.TaxPercent,
                TypeName = r.RoomType!.Name, r.Occupancy, r.RegularRate,
                Amenities = r.RoomAmenities.Select(a => a.Amenity!.Name).OrderBy(n => n).ToList(),
                Image = r.HotelRoomImages.Where(i => i.FileName != null).OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
                    .Select(i => i.FileName).FirstOrDefault(),
            }).ToListAsync(ct);

        var items = page.Select(r =>
        {
            var price = BookingRules.Price(r.RegularRate, nights, r.TaxPercent);
            return new RoomSummary(r.Id, r.Name, r.HotelId, r.HotelName, r.TypeName, r.Amenities, r.Occupancy,
                r.Image is null ? null : images.UrlFor(r.Image), r.RegularRate, nights, price.Subtotal,
                price.TaxPercent, price.Tax, price.Total, BookingRules.Currency, null, 0);
        }).ToList();

        return new RoomSearchResult(new PagedResult<RoomSummary>(items, search.Page, PageSize, total), anyRooms);
    }
}
