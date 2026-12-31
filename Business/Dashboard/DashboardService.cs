using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Dashboard;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Business.Dashboard;

/// <summary>Occupancy, revenue and tax of a period (architecture 6.9, requirements DB-01 and DB-02).</summary>
public sealed class DashboardService(IDbContextFactory<CoreDbContext> contexts, HotelClock clock, IConfiguration configuration)
    : IDashboardService
{
    /// <summary>A longer period would make the available room-nights outgrow their type and the page unreadable.</summary>
    public const int MaxDays = 366;

    private sealed record Stay(int HotelId, DateOnly CheckIn, DateOnly CheckOut, decimal? NightlyRate, decimal Subtotal, decimal Tax);

    private sealed record HotelInfo(int HotelId, string Name, string TimeZoneId, bool IsActive, int ActiveRooms);

    public async Task<DashboardData> GetAsync(Actor a, int? hotelId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin);
        Validate(from, to);

        await using var db = await contexts.CreateDbContextAsync(ct);
        var hotels = await db.Hotels.AsNoTracking().Where(h => hotelId == null || h.Id == hotelId)
            .OrderBy(h => h.Name).ThenBy(h => h.Id)
            .Select(h => new HotelInfo(h.Id, h.Name, h.TimeZoneId, h.IsActive, h.Rooms.Count(r => r.IsActive && !r.IsDeleted)))
            .ToListAsync(ct);
        if (hotelId is not null && hotels.Count == 0)
            throw new AppException(ErrorCodes.NotFound, "Hotel not found.");

        // Without a period each hotel has its own current month: it is not the same day everywhere.
        var periods = hotels.ToDictionary(h => h.HotelId, h => PeriodOf(h, from, to));
        var stays = await ReadStaysAsync(db, hotelId, periods.Values, ct);

        var byHotel = new List<HotelFigures>();
        foreach (var hotel in hotels)
        {
            var (start, end) = periods[hotel.HotelId];
            var figures = Measure(hotel.ActiveRooms, start, end, stays.Where(s => s.HotelId == hotel.HotelId));
            // A switched-off hotel without activity in the period is only noise.
            if (hotel.IsActive || figures.BookedRoomNights > 0)
                byHotel.Add(new HotelFigures(hotel.HotelId, hotel.Name, figures));
        }

        var (shownFrom, shownTo) = periods.Count == 0
            ? (from is { } f && to is { } t ? (f, t) : MonthOf(clock.Today("UTC")))
            : (periods.Values.Min(p => p.From), periods.Values.Max(p => p.To));

        var total = Sum(byHotel.Select(h => h.Figures));
        var emailEnabled = !string.IsNullOrWhiteSpace(configuration["Email:Host"]);
        // Bookings with at least one failed email, whatever the period or hotel.
        var failed = await db.EmailMessages.Where(e => e.Status == EmailStatus.Failed).Select(e => e.BookingId).Distinct().CountAsync(ct);
        return new DashboardData(shownFrom, shownTo, total, byHotel, emailEnabled, failed);
    }

    private static void Validate(DateOnly? from, DateOnly? to)
    {
        if (from is { } f && to is { } t)
        {
            if (t < f)
                throw FieldErrors.One("to", "Choose a last day that is not before the first day.");
            if (t.DayNumber - f.DayNumber + 1 > MaxDays)
                throw FieldErrors.One("to", $"Choose a period of at most {MaxDays} days.");
        }
        else if (from is not null || to is not null)
        {
            throw FieldErrors.One(from is null ? "from" : "to", "Choose both the first and the last day.");
        }
    }

    private (DateOnly From, DateOnly To) PeriodOf(HotelInfo hotel, DateOnly? from, DateOnly? to) =>
        from is { } f && to is { } t ? (f, t) : MonthOf(clock.Today(hotel.TimeZoneId));

    private static (DateOnly From, DateOnly To) MonthOf(DateOnly day)
    {
        var first = new DateOnly(day.Year, day.Month, 1);
        return (first, first.AddMonths(1).AddDays(-1));
    }

    private static async Task<List<Stay>> ReadStaysAsync(CoreDbContext db, int? hotelId,
        IEnumerable<(DateOnly From, DateOnly To)> periods, CancellationToken ct)
    {
        var list = periods.ToList();
        if (list.Count == 0) return [];

        // One query for the widest period; each hotel is measured against its own below.
        var first = list.Min(p => p.From);
        var after = list.Max(p => p.To).AddDays(1);
        BookingStatus[] counted = [BookingStatus.Confirmed, BookingStatus.CheckedIn, BookingStatus.CheckedOut];
        return await db.Bookings.AsNoTracking()
            .Where(b => counted.Contains(b.Status) && b.CheckOut > b.CheckIn && b.CheckIn < after && b.CheckOut > first
                && (hotelId == null || b.Room!.HotelId == hotelId))
            .Select(b => new Stay(b.Room!.HotelId, b.CheckIn, b.CheckOut, b.NightlyRate, b.Subtotal, b.Tax))
            .ToListAsync(ct);
    }

    private static DashboardFigures Measure(int activeRooms, DateOnly from, DateOnly to, IEnumerable<Stay> stays)
    {
        var days = to.DayNumber - from.DayNumber + 1;
        var available = activeRooms * days;
        var booked = 0;
        decimal revenue = 0, tax = 0;
        foreach (var stay in stays)
        {
            var nights = stay.CheckOut.DayNumber - stay.CheckIn.DayNumber;
            var inside = Math.Min(stay.CheckOut.DayNumber, to.DayNumber + 1) - Math.Max(stay.CheckIn.DayNumber, from.DayNumber);
            if (nights <= 0 || inside <= 0) continue;

            booked += inside;
            // A migrated booking has no rate: its subtotal is shared over its nights.
            revenue += Money(stay.NightlyRate is { } rate ? rate * inside : stay.Subtotal * inside / nights);
            tax += Money(stay.Tax * inside / nights);
        }

        return new DashboardFigures(Percent(booked, available), booked, available, revenue, tax);
    }

    private static DashboardFigures Sum(IEnumerable<DashboardFigures> parts)
    {
        var list = parts.ToList();
        var booked = list.Sum(p => p.BookedRoomNights);
        var available = list.Sum(p => p.AvailableRoomNights);
        return new DashboardFigures(Percent(booked, available), booked, available,
            list.Sum(p => p.Revenue), list.Sum(p => p.Tax));
    }

    private static decimal Percent(int booked, int available) =>
        available <= 0 ? 0 : Math.Round(booked * 100m / available, 1, MidpointRounding.AwayFromZero);

    private static decimal Money(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
