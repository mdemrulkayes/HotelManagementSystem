using Business.Shared;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using BookingStatus = DataAccess.Data.BookingStatus;
using Contract = Common.Contracts.Bookings;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>Search with dates, quotes and reading a booking: E5, E7, E11.</summary>
public sealed class BookingReadTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly DateOnly Day = BookingShop.Day10;

    private static RoomSearch Stay(DateOnly from, DateOnly to, int guests = 1) =>
        new(from, to, guests, null, null, null, null);

    private static async Task<List<string>> NamesAsync(BookingShop shop, DateOnly from, DateOnly to) =>
        (await shop.Search().HandleAsync(Stay(from, to), Token)).Rooms.Items.Select(r => r.Name).ToList();

    [Theory]
    [InlineData("2026-07-09", "2026-07-11", false)]
    [InlineData("2026-07-11", "2026-07-12", false)]
    [InlineData("2026-07-12", "2026-07-14", false)]
    [InlineData("2026-07-09", "2026-07-14", false)]
    [InlineData("2026-07-08", "2026-07-10", true)]
    [InlineData("2026-07-13", "2026-07-15", true)]
    public async Task A_room_with_a_blocking_booking_is_absent_from_overlapping_searches_only(string from, string to, bool offered)
    {
        await using var shop = await BookingShop.OpenAsync();
        await shop.InsertAsync(BookingShop.Bob, Day, Day.AddDays(3), BookingStatus.Confirmed);

        var names = await NamesAsync(shop, DateOnly.Parse(from), DateOnly.Parse(to));

        Assert.Equal(offered, names.Contains("Sea view"));
    }

    [Fact]
    public async Task Search_and_quote_agree_for_every_status_and_for_lapsed_and_live_holds()
    {
        await using var shop = await BookingShop.OpenAsync();
        var now = BookingShop.Now.UtcDateTime;
        var cases = new (BookingStatus Status, DateTime? Hold, bool Blocks)[]
        {
            (BookingStatus.Pending, now.AddMinutes(1), true),
            (BookingStatus.Pending, now, false),            // lapsed at exactly the expiry
            (BookingStatus.Pending, now.AddMinutes(-5), false),
            (BookingStatus.Pending, null, false),           // an old order without a hold
            (BookingStatus.Confirmed, null, true),
            (BookingStatus.CheckedIn, null, true),
            (BookingStatus.CheckedOut, null, false),
            (BookingStatus.Cancelled, null, false),
            (BookingStatus.Expired, null, false),
        };

        var n = 0;
        foreach (var (status, hold, blocks) in cases)
        {
            var room = await shop.RoomAsync($"R{n++}-{status}");
            await shop.InsertAsync(BookingShop.Bob, Day, Day.AddDays(2), status, hold, room.Id);

            var offered = (await NamesAsync(shop, Day, Day.AddDays(2))).Contains(room.Name);
            var quote = await shop.Quote().HandleAsync(BookingShop.Ann, room.Id, new StayQuery(Day, Day.AddDays(2), 1), Token);

            Assert.Equal(!blocks, offered);
            Assert.Equal(!blocks, quote.Available);
        }
    }

    [Fact]
    public async Task A_lapsed_hold_is_not_offered_as_taken_even_though_the_worker_has_not_expired_it()
    {
        await using var shop = await BookingShop.OpenAsync();
        await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2));
        Assert.DoesNotContain("Sea view", await NamesAsync(shop, Day, Day.AddDays(2)));

        shop.Clock.Set(BookingShop.Now.AddMinutes(31));

        Assert.Contains("Sea view", await NamesAsync(shop, Day, Day.AddDays(2)));
    }

    [Fact]
    public async Task Inactive_and_deleted_rooms_are_never_offered()
    {
        await using var shop = await BookingShop.OpenAsync();
        await shop.RoomAsync("x");
        await CatalogData.RoomAsync(shop.Database, shop.Hotel, shop.Type, "Off", active: false);
        await CatalogData.RoomAsync(shop.Database, shop.Hotel, shop.Type, "Gone", deleted: true);

        Assert.Equal(["Sea view", "x"], (await NamesAsync(shop, Day, Day.AddDays(1))).Order());
    }

    [Fact]
    public async Task A_quote_has_the_price_the_cancel_date_and_the_hotels_today()
    {
        await using var shop = await BookingShop.OpenAsync(tax: 10, rate: 120.50m);

        var quote = await shop.Quote().HandleAsync(BookingShop.Ann, shop.Room.Id, new StayQuery(Day, Day.AddDays(3), 2), Token);

        Assert.True(quote.Available);
        Assert.Null(quote.ActiveHold);
        Assert.Equal((3, 120.50m, 361.50m, 10m, 36.15m, 397.65m, "USD"),
            (quote.Nights, quote.NightlyRate, quote.Subtotal, quote.TaxPercent, quote.Tax, quote.Total, quote.Currency));
        Assert.Equal((2, new DateOnly(2026, 7, 8), true, new DateOnly(2026, 6, 15)),
            (quote.CancellationWindowDays, quote.CancelByDate, quote.CanCancelOnline, quote.HotelToday));
    }

    [Fact]
    public async Task Inside_the_window_a_booking_cannot_be_cancelled_online()
    {
        await using var shop = await BookingShop.OpenAsync();
        var tomorrow = new DateOnly(2026, 6, 16);

        var quote = await shop.Quote().HandleAsync(BookingShop.Ann, shop.Room.Id, new StayQuery(tomorrow, tomorrow.AddDays(1), 1), Token);

        Assert.False(quote.CanCancelOnline);
        Assert.Equal(new DateOnly(2026, 6, 14), quote.CancelByDate);
    }

    [Fact]
    public async Task A_quote_shows_the_callers_own_hold_for_exactly_these_dates_with_the_prices_it_was_made_with()
    {
        await using var shop = await BookingShop.OpenAsync(rate: 100, tax: 10);
        var held = await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2));
        await using (var db = shop.Database.Context())
            await db.HotelRooms.ExecuteUpdateAsync(s => s.SetProperty(r => r.RegularRate, 400m), Token);

        var own = await shop.Quote().HandleAsync(BookingShop.Ann, shop.Room.Id, new StayQuery(Day, Day.AddDays(2), 1), Token);
        var other = await shop.Quote().HandleAsync(BookingShop.Bob, shop.Room.Id, new StayQuery(Day, Day.AddDays(2), 1), Token);
        var otherDates = await shop.Quote().HandleAsync(BookingShop.Ann, shop.Room.Id, new StayQuery(Day, Day.AddDays(3), 1), Token);

        Assert.True(own.Available);
        Assert.Equal((held.BookingId, held.HoldExpiresAt), (own.ActiveHold!.BookingId, own.ActiveHold.HoldExpiresAt));
        Assert.Equal(220m, own.Total);
        Assert.False(other.Available);
        Assert.Null(other.ActiveHold);
        Assert.False(otherDates.Available);
        Assert.Null(otherDates.ActiveHold);
    }

    [Theory]
    [InlineData("2026-06-14", "2026-06-16", 1, "checkIn")]
    [InlineData("2026-07-10", "2026-07-10", 1, "checkOut")]
    [InlineData("2026-07-10", "2026-08-10", 1, "checkOut")]
    [InlineData("2026-07-10", "2026-07-12", 0, "guests")]
    [InlineData("2026-07-10", "2026-07-12", 3, "guests")]
    public async Task A_bad_quote_names_the_field(string from, string to, int guests, string field)
    {
        await using var shop = await BookingShop.OpenAsync();

        var failure = await Assert.ThrowsAsync<AppException>(() => shop.Quote().HandleAsync(
            BookingShop.Ann, shop.Room.Id, new StayQuery(DateOnly.Parse(from), DateOnly.Parse(to), guests), Token));

        Assert.Equal(ErrorCodes.ValidationFailed, failure.Code);
        Assert.Contains(field, failure.Errors!.Keys);
    }

    [Fact]
    public async Task A_quote_without_values_names_every_missing_field()
    {
        await using var shop = await BookingShop.OpenAsync();

        var failure = await Assert.ThrowsAsync<AppException>(() => shop.Quote().HandleAsync(
            BookingShop.Ann, shop.Room.Id, new StayQuery(null, null, null), Token));

        Assert.Equal(["checkIn", "checkOut", "guests"], failure.Errors!.Keys.Order());
    }

    [Fact]
    public async Task A_quote_is_judged_by_the_hotels_own_date_and_needs_a_guest_role_and_a_real_room()
    {
        await using var shop = await BookingShop.OpenAsync(zone: "Pacific/Auckland");
        var fifteenth = new DateOnly(2026, 6, 15);

        var past = await Assert.ThrowsAsync<AppException>(() => shop.Quote().HandleAsync(
            BookingShop.Ann, shop.Room.Id, new StayQuery(fifteenth, fifteenth.AddDays(1), 1), Token));
        var admin = await Assert.ThrowsAsync<AppException>(() => shop.Quote().HandleAsync(
            CatalogData.Admin, shop.Room.Id, new StayQuery(Day, Day.AddDays(1), 1), Token));
        var missing = await Assert.ThrowsAsync<AppException>(() => shop.Quote().HandleAsync(
            BookingShop.Ann, 999, new StayQuery(Day, Day.AddDays(1), 1), Token));

        Assert.Contains("checkIn", past.Errors!.Keys);
        Assert.Equal(ErrorCodes.Forbidden, admin.Code);
        Assert.Equal(ErrorCodes.NotFound, missing.Code);
    }

    [Fact]
    public async Task A_guest_reads_a_live_hold_with_its_payment_address_and_expiry()
    {
        await using var shop = await BookingShop.OpenAsync(tax: 10, rate: 120.50m);
        var held = await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(3), 2);

        var booking = await shop.Get().HandleAsync(BookingShop.Ann, held.BookingId, Token);

        Assert.Equal(Contract.BookingStatus.Pending, booking.Status);
        Assert.Equal(Contract.RefundState.None, booking.RefundState);
        Assert.False(booking.PaymentReceived);
        Assert.Equal((held.PaymentUrl, held.HoldExpiresAt), (booking.PaymentUrl, booking.HoldExpiresAt));
        Assert.Equal((held.Reference, shop.Room.Id, "Sea view", "Grand"), (booking.Reference, booking.RoomId, booking.RoomName, booking.HotelName));
        Assert.Equal((Day, Day.AddDays(3), 2, 3), (booking.CheckIn, booking.CheckOut, booking.Guests, booking.Nights));
        Assert.Equal((120.50m, 361.50m, 10m, 36.15m, 397.65m, "USD"),
            (booking.NightlyRate, booking.Subtotal, booking.TaxPercent, booking.Tax, booking.Total, booking.Currency));
    }

    [Fact]
    public async Task A_lapsed_hold_is_read_as_expired_without_an_address_before_the_worker_stores_it()
    {
        await using var shop = await BookingShop.OpenAsync();
        var held = await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2));
        shop.Clock.Set(BookingShop.Now.AddMinutes(31));

        var booking = await shop.Get().HandleAsync(BookingShop.Ann, held.BookingId, Token);

        Assert.Equal(Contract.BookingStatus.Expired, booking.Status);
        Assert.Null(booking.PaymentUrl);
        Assert.Null(booking.HoldExpiresAt);
        Assert.Equal(BookingStatus.Pending, (await shop.LoadAsync(held.BookingId)).Status);
    }

    [Fact]
    public async Task Payment_received_is_true_only_when_verified_and_a_legacy_flag_grants_nothing()
    {
        await using var shop = await BookingShop.OpenAsync();
        var legacy = await shop.InsertAsync(BookingShop.Ann, Day, Day.AddDays(1), BookingStatus.Confirmed);
        var verified = await shop.InsertAsync(BookingShop.Ann, Day.AddDays(5), Day.AddDays(6), BookingStatus.Confirmed);
        await using (var db = shop.Database.Context())
        {
            await db.Bookings.Where(b => b.Id == legacy).ExecuteUpdateAsync(s => s.SetProperty(b => b.LegacyIsPaid, true), Token);
            await db.Bookings.Where(b => b.Id == verified).ExecuteUpdateAsync(s => s.SetProperty(b => b.PaymentReceivedUtc, BookingShop.Now.UtcDateTime), Token);
        }

        Assert.False((await shop.Get().HandleAsync(BookingShop.Ann, legacy, Token)).PaymentReceived);
        Assert.True((await shop.Get().HandleAsync(BookingShop.Ann, verified, Token)).PaymentReceived);
    }

    [Fact]
    public async Task Someone_elses_booking_and_a_missing_one_are_both_not_found()
    {
        await using var shop = await BookingShop.OpenAsync();
        var annsId = (await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2))).BookingId;
        var orphan = await shop.InsertAsync(null, Day.AddDays(9), Day.AddDays(10), BookingStatus.Confirmed);

        foreach (var id in new[] { annsId, orphan, 99999 })
        {
            var failure = await Assert.ThrowsAsync<AppException>(() => shop.Get().HandleAsync(BookingShop.Bob, id, Token));
            Assert.Equal(ErrorCodes.NotFound, failure.Code);
        }
    }

    [Fact]
    public async Task An_admin_only_account_does_not_use_the_guest_booking_read()
    {
        await using var shop = await BookingShop.OpenAsync();
        var annsId = (await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2))).BookingId;

        var failure = await Assert.ThrowsAsync<AppException>(() => shop.Get().HandleAsync(CatalogData.Admin, annsId, Token));

        Assert.Equal(ErrorCodes.Forbidden, failure.Code);
    }

    [Fact]
    public async Task Search_prices_the_stay_with_the_hotels_tax()
    {
        await using var shop = await BookingShop.OpenAsync(tax: 7.5m, rate: 99.99m);

        var result = await shop.Search().HandleAsync(Stay(Day, Day.AddDays(3)), Token);

        var room = Assert.Single(result.Rooms.Items);
        Assert.Equal((3, 299.97m, 22.50m, 322.47m), (room.Nights, room.Subtotal, room.Tax, room.Total));
    }
}
