using Business.Dashboard;
using Business.Shared;
using Common.Contracts.Shared;
using DataAccess.Data;
using HotelManagementSystem.UnitTests.Business;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace HotelManagementSystem.UnitTests.Dashboard;

/// <summary>DashboardService on a real SQL Server (architecture 6.9; AC-DB-01, AC-DB-02).</summary>
public sealed class DashboardServiceTests : IAsyncLifetime
{
    private static readonly DateOnly Jan1 = new(2027, 1, 1);
    private static readonly DateOnly Jan10 = new(2027, 1, 10);

    private SqlDatabase? _database;
    private ControlledTime _time = new(new DateTimeOffset(2027, 1, 15, 12, 0, 0, TimeSpan.Zero));

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private SqlDatabase Database => _database!;

    public async ValueTask InitializeAsync() => _database = await SqlDatabase.CreateAsync();

    public async ValueTask DisposeAsync()
    {
        if (_database is not null)
            await _database.DisposeAsync();
    }

    private DashboardService Service(string? emailHost = null) => new(Database.Factory(), new HotelClock(_time),
        new ConfigurationBuilder().AddInMemoryCollection(emailHost is null ? [] : [new("Email:Host", emailHost)]).Build());

    private async Task<(Hotel Hotel, HotelRoom[] Rooms)> HotelWithRoomsAsync(int rooms, string name = "Grand",
        string zone = "Etc/UTC")
    {
        var hotel = await CatalogData.HotelAsync(Database, name, zone);
        var type = await CatalogData.TypeAsync(Database, "Type of " + name);
        var list = new List<HotelRoom>();
        for (var i = 1; i <= rooms; i++)
            list.Add(await CatalogData.RoomAsync(Database, hotel, type, $"{name} {i}"));
        return (hotel, list.ToArray());
    }

    private async Task StayAsync(HotelRoom room, DateOnly checkIn, DateOnly checkOut, decimal? rate = 100,
        decimal taxPercent = 10, BookingStatus status = BookingStatus.Confirmed, decimal? subtotal = null,
        decimal? tax = null, bool legacy = false)
    {
        var nights = Math.Max(1, checkOut.DayNumber - checkIn.DayNumber);
        var sub = subtotal ?? (rate ?? 0) * nights;
        var taxAmount = tax ?? Math.Round(sub * taxPercent / 100, 2);
        await using var db = Database.Context();
        db.Bookings.Add(new Booking
        {
            RoomId = room.Id, GuestName = "Ann", CheckIn = checkIn, CheckOut = checkOut, NightlyRate = rate,
            TaxPercent = taxPercent, Subtotal = sub, Tax = taxAmount, Total = sub + taxAmount, Status = status,
            CancellationWindowDays = 2, LegacyIsPaid = legacy ? true : null,
        });
        await db.SaveChangesAsync(Token);
    }

    private static async Task<AppException> RefusedAsync(Func<Task> action) => await Assert.ThrowsAsync<AppException>(action);

    [Fact]
    public async Task Two_rooms_ten_days_and_one_booking_of_three_nights_give_15_percent_300_and_30()
    {
        var (_, rooms) = await HotelWithRoomsAsync(2);
        await StayAsync(rooms[0], new(2027, 1, 3), new(2027, 1, 6));
        // Not counted: outside the period, and the states without a stay.
        await StayAsync(rooms[1], new(2027, 2, 1), new(2027, 2, 4));
        await StayAsync(rooms[1], new(2026, 12, 20), new(2026, 12, 24));
        await StayAsync(rooms[1], new(2027, 1, 3), new(2027, 1, 6), status: BookingStatus.Cancelled);
        await StayAsync(rooms[1], new(2027, 1, 3), new(2027, 1, 6), status: BookingStatus.Expired);
        await StayAsync(rooms[1], new(2027, 1, 3), new(2027, 1, 6), status: BookingStatus.Pending);

        var data = await Service().GetAsync(CatalogData.Admin, null, Jan1, Jan10, Token);

        Assert.Equal(15m, data.Total.OccupancyPercent);
        Assert.Equal(3, data.Total.BookedRoomNights);
        Assert.Equal(20, data.Total.AvailableRoomNights);
        Assert.Equal(300m, data.Total.Revenue);
        Assert.Equal(30m, data.Total.Tax);
        Assert.Equal((Jan1, Jan10), (data.From, data.To));
        Assert.False(data.EmailEnabled);
        Assert.Equal(0, data.EmailFailedCount);
    }

    [Fact]
    public async Task Checked_in_and_checked_out_stays_count_too()
    {
        var (_, rooms) = await HotelWithRoomsAsync(1);
        await StayAsync(rooms[0], new(2027, 1, 1), new(2027, 1, 3), status: BookingStatus.CheckedIn);
        await StayAsync(rooms[0], new(2027, 1, 3), new(2027, 1, 5), status: BookingStatus.CheckedOut);

        var data = await Service().GetAsync(CatalogData.Admin, null, Jan1, Jan10, Token);

        Assert.Equal(4, data.Total.BookedRoomNights);
        Assert.Equal(40m, data.Total.OccupancyPercent);
    }

    [Fact]
    public async Task A_stay_cut_by_the_period_counts_only_its_nights_inside_and_the_same_share_of_its_tax()
    {
        var (_, rooms) = await HotelWithRoomsAsync(1);
        // 5 nights, 8 to 12 January; the period holds 10, 11 and 12 January (the last day is inclusive).
        await StayAsync(rooms[0], new(2027, 1, 8), new(2027, 1, 13));
        // Leaves the period at its end: nights of 29 and 30 January fall inside a period up to 30 January.
        await StayAsync(rooms[0], new(2027, 1, 29), new(2027, 2, 3));

        var inside = await Service().GetAsync(CatalogData.Admin, null, Jan10, new(2027, 1, 12), Token);
        Assert.Equal(3, inside.Total.BookedRoomNights);
        Assert.Equal(3, inside.Total.AvailableRoomNights);
        Assert.Equal(100m, inside.Total.OccupancyPercent);
        Assert.Equal(300m, inside.Total.Revenue);
        Assert.Equal(30m, inside.Total.Tax);   // 50.00 x 3 / 5

        var end = await Service().GetAsync(CatalogData.Admin, null, new(2027, 1, 25), new(2027, 1, 30), Token);
        Assert.Equal(2, end.Total.BookedRoomNights);
        Assert.Equal(200m, end.Total.Revenue);
        Assert.Equal(20m, end.Total.Tax);      // 50.00 x 2 / 5
    }

    [Fact]
    public async Task A_stay_that_covers_the_whole_period_counts_every_day_of_it()
    {
        var (_, rooms) = await HotelWithRoomsAsync(1);
        await StayAsync(rooms[0], new(2026, 12, 1), new(2027, 3, 1), rate: 50, taxPercent: 0);

        var data = await Service().GetAsync(CatalogData.Admin, null, Jan1, Jan10, Token);

        Assert.Equal(10, data.Total.BookedRoomNights);
        Assert.Equal(500m, data.Total.Revenue);
        Assert.Equal(0m, data.Total.Tax);
    }

    [Fact]
    public async Task A_migrated_booking_without_a_rate_shares_its_subtotal_over_its_nights()
    {
        var (_, rooms) = await HotelWithRoomsAsync(1);
        await StayAsync(rooms[0], new(2027, 1, 2), new(2027, 1, 5), rate: null, subtotal: 300, tax: 0, legacy: true);

        var data = await Service().GetAsync(CatalogData.Admin, null, Jan1, new(2027, 1, 3), Token);

        Assert.Equal(2, data.Total.BookedRoomNights);
        Assert.Equal(200m, data.Total.Revenue);
        Assert.Equal(0m, data.Total.Tax);
    }

    [Fact]
    public async Task Tax_of_a_part_is_rounded_half_up_and_not_to_even()
    {
        var (_, rooms) = await HotelWithRoomsAsync(1);
        // Tax 0.05 over 2 nights: one night is 0.025, which half-up makes 0.03 (to-even would make 0.02).
        await StayAsync(rooms[0], new(2027, 1, 1), new(2027, 1, 3), rate: 0.05m, subtotal: 0.10m, tax: 0.05m);
        // Tax 10.00 over 3 nights: one night is 3.3333, so 3.33.
        await StayAsync(rooms[0], new(2027, 1, 4), new(2027, 1, 7), rate: 10, subtotal: 30, tax: 10);

        var first = await Service().GetAsync(CatalogData.Admin, null, Jan1, Jan1, Token);
        Assert.Equal(0.03m, first.Total.Tax);
        Assert.Equal(0.05m, first.Total.Revenue);

        var second = await Service().GetAsync(CatalogData.Admin, null, new(2027, 1, 4), new(2027, 1, 4), Token);
        Assert.Equal(3.33m, second.Total.Tax);
    }

    [Fact]
    public async Task Occupancy_has_one_decimal_rounded_half_up()
    {
        var (_, rooms) = await HotelWithRoomsAsync(1);
        await StayAsync(rooms[0], new(2027, 1, 1), new(2027, 1, 2));

        // 1 of 3 nights is 33.333...
        var data = await Service().GetAsync(CatalogData.Admin, null, Jan1, new(2027, 1, 3), Token);

        Assert.Equal(33.3m, data.Total.OccupancyPercent);
    }

    [Fact]
    public async Task Bookings_with_invalid_dates_are_left_out()
    {
        var (_, rooms) = await HotelWithRoomsAsync(1);
        // Only a migrated row may break the date rule (the check allows it for a legacy row).
        await StayAsync(rooms[0], new(2027, 1, 5), new(2027, 1, 5), legacy: true);
        await StayAsync(rooms[0], new(2027, 1, 8), new(2027, 1, 4), legacy: true);
        await StayAsync(rooms[0], new(2027, 1, 2), new(2027, 1, 3));

        var data = await Service().GetAsync(CatalogData.Admin, null, Jan1, Jan10, Token);

        Assert.Equal(1, data.Total.BookedRoomNights);
        Assert.Equal(100m, data.Total.Revenue);
    }

    [Fact]
    public async Task Deactivated_and_deleted_rooms_give_no_nights_but_their_stays_still_count()
    {
        var (hotel, rooms) = await HotelWithRoomsAsync(1);
        var type = await CatalogData.TypeAsync(Database, "Other");
        var off = await CatalogData.RoomAsync(Database, hotel, type, "Off", active: false);
        var gone = await CatalogData.RoomAsync(Database, hotel, type, "Gone", deleted: true);
        await StayAsync(rooms[0], new(2027, 1, 1), new(2027, 1, 6));
        await StayAsync(off, new(2027, 1, 1), new(2027, 1, 9));

        var data = await Service().GetAsync(CatalogData.Admin, null, Jan1, Jan10, Token);

        Assert.Equal(10, data.Total.AvailableRoomNights);
        Assert.Equal(13, data.Total.BookedRoomNights);
        Assert.Equal(130m, data.Total.OccupancyPercent);
        Assert.NotEqual(0, gone.Id);
    }

    [Fact]
    public async Task With_no_rooms_everything_is_zero_and_nothing_fails()
    {
        await CatalogData.HotelAsync(Database);

        var data = await Service().GetAsync(CatalogData.Admin, null, Jan1, Jan10, Token);

        Assert.Equal(new(0m, 0, 0, 0m, 0m), data.Total);
        Assert.Single(data.ByHotel);
    }

    [Fact]
    public async Task With_no_hotel_at_all_the_figures_are_zero_and_the_period_is_this_month()
    {
        var data = await Service().GetAsync(CatalogData.Admin, null, null, null, Token);

        Assert.Equal(new(0m, 0, 0, 0m, 0m), data.Total);
        Assert.Empty(data.ByHotel);
        Assert.Equal((new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31)), (data.From, data.To));
    }

    [Fact]
    public async Task Rooms_without_bookings_give_zero_occupancy_of_their_nights()
    {
        await HotelWithRoomsAsync(2);

        var data = await Service().GetAsync(CatalogData.Admin, null, Jan1, Jan10, Token);

        Assert.Equal(new(0m, 0, 20, 0m, 0m), data.Total);
    }

    [Fact]
    public async Task The_hotel_filter_narrows_the_figures_and_the_table_to_that_hotel()
    {
        var (first, firstRooms) = await HotelWithRoomsAsync(1, "Harbour");
        var (second, secondRooms) = await HotelWithRoomsAsync(2, "Hillside");
        await StayAsync(firstRooms[0], new(2027, 1, 1), new(2027, 1, 3));
        await StayAsync(secondRooms[0], new(2027, 1, 1), new(2027, 1, 6), rate: 200);

        var all = await Service().GetAsync(CatalogData.Admin, null, Jan1, Jan10, Token);
        var one = await Service().GetAsync(CatalogData.Admin, second.Id, Jan1, Jan10, Token);

        Assert.Equal(["Harbour", "Hillside"], all.ByHotel.Select(h => h.HotelName));
        Assert.Equal(7, all.Total.BookedRoomNights);
        Assert.Equal(30, all.Total.AvailableRoomNights);
        Assert.Equal(1200m, all.Total.Revenue);
        Assert.Equal(first.Id, all.ByHotel[0].HotelId);
        var only = Assert.Single(one.ByHotel);
        Assert.Equal(second.Id, only.HotelId);
        Assert.Equal(one.Total, only.Figures);
        Assert.Equal(1000m, one.Total.Revenue);
        Assert.Equal(20, one.Total.AvailableRoomNights);
        Assert.Equal(25m, one.Total.OccupancyPercent);
    }

    [Fact]
    public async Task An_unknown_hotel_is_not_found()
    {
        var failure = await RefusedAsync(() => Service().GetAsync(CatalogData.Admin, 999, Jan1, Jan10, Token));

        Assert.Equal(ErrorCodes.NotFound, failure.Code);
    }

    [Fact]
    public async Task A_hotel_that_is_off_shows_only_when_it_had_stays()
    {
        var (_, rooms) = await HotelWithRoomsAsync(1, "Closed");
        await using (var db = Database.Context())
            await db.Hotels.ExecuteUpdateAsync(s => s.SetProperty(h => h.IsActive, false), Token);
        var (_, open) = await HotelWithRoomsAsync(1, "Open");

        var none = await Service().GetAsync(CatalogData.Admin, null, Jan1, Jan10, Token);
        Assert.Equal(["Open"], none.ByHotel.Select(h => h.HotelName));

        await StayAsync(rooms[0], new(2027, 1, 1), new(2027, 1, 2));
        var some = await Service().GetAsync(CatalogData.Admin, null, Jan1, Jan10, Token);
        Assert.Equal(["Closed", "Open"], some.ByHotel.Select(h => h.HotelName));
        Assert.NotEmpty(open);
    }

    [Fact]
    public async Task Without_a_period_each_hotel_uses_the_current_month_of_its_own_date()
    {
        // 12:00 UTC on 31 March: already 1 April on Kiritimati (UTC+14), still 31 March in Pago Pago (UTC-11).
        _time = new ControlledTime(new DateTimeOffset(2027, 3, 31, 12, 0, 0, TimeSpan.Zero));
        await HotelWithRoomsAsync(1, "East", "Pacific/Kiritimati");
        await HotelWithRoomsAsync(1, "West", "Pacific/Pago_Pago");

        var data = await Service().GetAsync(CatalogData.Admin, null, null, null, Token);

        Assert.Equal(30, data.ByHotel.Single(h => h.HotelName == "East").Figures.AvailableRoomNights);   // April
        Assert.Equal(31, data.ByHotel.Single(h => h.HotelName == "West").Figures.AvailableRoomNights);   // March
        Assert.Equal(61, data.Total.AvailableRoomNights);
        Assert.Equal((new DateOnly(2027, 3, 1), new DateOnly(2027, 4, 30)), (data.From, data.To));

        var west = await Service().GetAsync(CatalogData.Admin, data.ByHotel.Single(h => h.HotelName == "West").HotelId,
            null, null, Token);
        Assert.Equal((new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 31)), (west.From, west.To));
    }

    [Fact]
    public async Task An_unknown_time_zone_counts_as_utc_and_does_not_fail_the_page()
    {
        var (hotel, _) = await HotelWithRoomsAsync(1);
        await using (var db = Database.Context())
            await db.Hotels.Where(h => h.Id == hotel.Id).ExecuteUpdateAsync(s => s.SetProperty(h => h.TimeZoneId, "Nowhere/Land"), Token);

        var data = await Service().GetAsync(CatalogData.Admin, null, null, null, Token);

        Assert.Equal(31, data.Total.AvailableRoomNights);
    }

    [Fact]
    public async Task Email_is_on_when_a_mail_host_is_set()
    {
        Assert.False((await Service().GetAsync(CatalogData.Admin, null, Jan1, Jan10, Token)).EmailEnabled);
        Assert.False((await Service("  ").GetAsync(CatalogData.Admin, null, Jan1, Jan10, Token)).EmailEnabled);
        Assert.True((await Service("smtp.example.test").GetAsync(CatalogData.Admin, null, Jan1, Jan10, Token)).EmailEnabled);
    }

    [Theory]
    [InlineData("2027-01-10", "2027-01-09")]
    [InlineData("2027-01-01", "2028-06-01")]
    public async Task A_period_that_ends_before_it_starts_or_is_too_long_is_refused_on_the_to_field(string from, string to)
    {
        var failure = await RefusedAsync(() => Service().GetAsync(CatalogData.Admin, null, DateOnly.Parse(from), DateOnly.Parse(to), Token));

        Assert.Equal(ErrorCodes.ValidationFailed, failure.Code);
        Assert.True(failure.Errors!.ContainsKey("to"));
    }

    [Fact]
    public async Task A_period_with_one_end_only_is_refused()
    {
        var failure = await RefusedAsync(() => Service().GetAsync(CatalogData.Admin, null, Jan1, null, Token));

        Assert.True(failure.Errors!.ContainsKey("to"));
        Assert.True((await RefusedAsync(() => Service().GetAsync(CatalogData.Admin, null, null, Jan1, Token))).Errors!.ContainsKey("from"));
    }

    [Fact]
    public async Task A_period_of_one_day_and_the_longest_period_are_allowed()
    {
        await HotelWithRoomsAsync(1);

        var one = await Service().GetAsync(CatalogData.Admin, null, Jan1, Jan1, Token);
        var year = await Service().GetAsync(CatalogData.Admin, null, Jan1, Jan1.AddDays(DashboardService.MaxDays - 1), Token);

        Assert.Equal(1, one.Total.AvailableRoomNights);
        Assert.Equal(DashboardService.MaxDays, year.Total.AvailableRoomNights);
    }

    [Fact]
    public async Task Only_an_admin_may_read_the_figures()
    {
        await HotelWithRoomsAsync(1);

        Assert.Equal(1, (await Service().GetAsync(CatalogData.Admin, null, Jan1, Jan1, Token)).Total.AvailableRoomNights);
        foreach (var other in new[] { CatalogData.Developer, CatalogData.Guest, CatalogData.Person("nobody") })
        {
            var failure = await RefusedAsync(() => Service().GetAsync(other, null, Jan1, Jan10, Token));
            Assert.Equal(ErrorCodes.Forbidden, failure.Code);
        }
    }
}
