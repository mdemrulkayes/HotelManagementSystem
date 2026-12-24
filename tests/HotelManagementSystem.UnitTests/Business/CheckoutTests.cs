using Business.Payments;
using Business.Shared;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using BookingStatus = DataAccess.Data.BookingStatus;
using RefundState = DataAccess.Data.RefundState;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>E9 against a real SQL Server: holds, double booking, resuming and the money (architecture 6.2 and 6.3).</summary>
public sealed class CheckoutTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly DateOnly Day = BookingShop.Day10;

    [Fact]
    public async Task A_guest_gets_a_hold_and_a_payment_address_with_the_prices_of_the_server()
    {
        await using var shop = await BookingShop.OpenAsync(tax: 10, rate: 120.50m);

        var result = await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(3));

        Assert.False(result.Resumed);
        Assert.Equal(BookingRules.Reference(result.BookingId), result.Reference);
        Assert.StartsWith("HB-", result.Reference);
        Assert.Equal(BookingShop.Now.UtcDateTime.AddMinutes(30), result.HoldExpiresAt);
        var stored = await shop.LoadAsync(result.BookingId);
        Assert.Equal(BookingStatus.Pending, stored.Status);
        Assert.Equal("ann", stored.UserId);
        Assert.Equal("ann Guest", stored.GuestName);
        Assert.Equal("ann@example.test", stored.GuestEmail);
        Assert.Equal((120.50m, 10m, 361.50m, 36.15m, 397.65m, 2), (stored.NightlyRate, stored.TaxPercent, stored.Subtotal,
            stored.Tax, stored.Total, stored.CancellationWindowDays));
        Assert.Equal(1, stored.Guests);
        Assert.Equal(BookingShop.Now.UtcDateTime, stored.CreatedUtc);
        Assert.Null(stored.PaymentReceivedUtc);
        Assert.Null(stored.PaymentSettledUtc);
        Assert.Equal(RefundState.None, stored.RefundState);
        // The session id and address are stored, and only then given out.
        var session = Assert.Single(shop.Gateway.Sessions);
        Assert.Equal(session.Id, stored.StripeSessionId);
        Assert.Equal(session.Url, stored.CheckoutUrl);
        Assert.Equal(session.Url, result.PaymentUrl);
        // The first history row.
        var change = Assert.Single(stored.StatusChanges);
        Assert.Equal((BookingStatus.Pending, null, "ann"), (change.Status, change.RefundState, change.ActorUserId));
    }

    [Fact]
    public async Task The_provider_is_asked_for_exactly_the_total_in_cents_and_the_session_outlives_the_hold()
    {
        // 120.50 x 3 nights at 10 % = 361.50 + 36.15 (AC-M4-01); 99.99 x 3 at 7.5 % rounds 22.4978 up.
        await using var shop = await BookingShop.OpenAsync(tax: 10, rate: 120.50m);
        var cheap = await shop.RoomAsync("Cheap", 99.99m);
        await using (var db = shop.Database.Context())
            await db.Hotels.ExecuteUpdateAsync(s => s.SetProperty(h => h.TaxPercent, 7.5m), Token);

        var first = await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(3), roomId: cheap.Id);
        var request = Assert.Single(shop.Gateway.Requests);

        Assert.Equal(32247, request.AmountCents);
        Assert.Equal("usd", request.Currency);
        Assert.Equal($"hms-checkout-{first.BookingId}", request.IdempotencyKey);
        Assert.Equal(first.BookingId, request.BookingId);
        Assert.Equal(first.Reference, request.Reference);
        Assert.Equal(first.HoldExpiresAt.AddMinutes(5), request.ExpiresAtUtc);
        Assert.Equal(DateTimeKind.Utc, request.ExpiresAtUtc.Kind);
        Assert.Contains("Cheap", request.ProductName);
        Assert.Equal(322.47m, (await shop.LoadAsync(first.BookingId)).Total);
    }

    [Theory]
    [InlineData("2026-07-13", "2026-07-15", true)]   // starts the day the other leaves
    [InlineData("2026-07-08", "2026-07-10", true)]   // leaves the day the other arrives
    [InlineData("2026-07-09", "2026-07-11", false)]
    [InlineData("2026-07-11", "2026-07-12", false)]
    [InlineData("2026-07-12", "2026-07-14", false)]
    [InlineData("2026-07-09", "2026-07-14", false)]
    [InlineData("2026-07-10", "2026-07-13", false)]
    public async Task Stays_that_only_touch_do_not_clash_and_any_overlap_does(string from, string to, bool free)
    {
        await using var shop = await BookingShop.OpenAsync();
        await shop.InsertAsync(BookingShop.Bob, Day, Day.AddDays(3), BookingStatus.Confirmed);

        var attempt = shop.CheckoutAsync(BookingShop.Ann, DateOnly.Parse(from), DateOnly.Parse(to));

        if (free)
            Assert.NotNull((await attempt).PaymentUrl);
        else
            Assert.Equal(ErrorCodes.RoomUnavailable, (await Assert.ThrowsAsync<AppException>(() => attempt)).Code);
    }

    [Theory]
    [InlineData(BookingStatus.Confirmed, true)]
    [InlineData(BookingStatus.CheckedIn, true)]
    [InlineData(BookingStatus.Expired, false)]
    [InlineData(BookingStatus.Cancelled, false)]
    [InlineData(BookingStatus.CheckedOut, false)]
    public async Task Only_confirmed_and_checked_in_bookings_block_the_room(BookingStatus status, bool blocks)
    {
        await using var shop = await BookingShop.OpenAsync();
        await shop.InsertAsync(BookingShop.Bob, Day, Day.AddDays(2), status);

        var attempt = shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2));

        if (blocks)
            Assert.Equal(ErrorCodes.RoomUnavailable, (await Assert.ThrowsAsync<AppException>(() => attempt)).Code);
        else
            Assert.NotNull((await attempt).PaymentUrl);
    }

    [Fact]
    public async Task Two_guests_for_the_same_dates_at_once_exactly_one_wins_every_time()
    {
        await using var shop = await BookingShop.OpenAsync();
        for (var round = 0; round < 20; round++)
        {
            var room = await shop.RoomAsync($"Room {round}");
            var start = new TaskCompletionSource();
            async Task<(CheckoutResult? Won, AppException? Lost)> Go(Actor who)
            {
                await start.Task;
                try
                {
                    return (await shop.CheckoutAsync(who, Day, Day.AddDays(2), roomId: room.Id), null);
                }
                catch (AppException e)
                {
                    return (null, e);
                }
            }

            var both = Task.WhenAll(Task.Run(() => Go(BookingShop.Ann), Token), Task.Run(() => Go(BookingShop.Bob), Token));
            start.SetResult();
            var outcomes = await both;

            var winner = Assert.Single(outcomes, o => o.Won is not null);
            var loser = Assert.Single(outcomes, o => o.Lost is not null);
            Assert.Equal(ErrorCodes.RoomUnavailable, loser.Lost!.Code);
            // One booking for the room: none was made for the loser.
            var booking = Assert.Single(await shop.AllAsync(room.Id));
            Assert.Equal(winner.Won!.BookingId, booking.Id);
            Assert.Equal(BookingStatus.Pending, booking.Status);
        }

        // One session for each winner and none for any loser.
        Assert.Equal(20, shop.Gateway.Sessions.Count);
    }

    [Fact]
    public async Task Repeating_checkout_for_the_same_room_and_dates_resumes_the_same_hold()
    {
        await using var shop = await BookingShop.OpenAsync();
        var first = await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2));
        shop.Clock.Set(BookingShop.Now.AddMinutes(10));

        var again = await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2));

        Assert.True(again.Resumed);
        Assert.Equal((first.BookingId, first.PaymentUrl, first.HoldExpiresAt), (again.BookingId, again.PaymentUrl, again.HoldExpiresAt));
        Assert.Single(await shop.AllAsync());
        // A resumed hold has its session stored already, so the provider is not asked again.
        Assert.Equal(1, shop.Gateway.CreateCalls);
    }

    [Fact]
    public async Task Another_guest_cannot_resume_the_hold_and_is_told_the_room_is_taken()
    {
        await using var shop = await BookingShop.OpenAsync();
        await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2));

        var failure = await Assert.ThrowsAsync<AppException>(() => shop.CheckoutAsync(BookingShop.Bob, Day, Day.AddDays(2)));

        Assert.Equal(ErrorCodes.RoomUnavailable, failure.Code);
        Assert.Null(failure.BookingId);
    }

    [Theory]
    [InlineData("2026-07-11", "2026-07-13")]   // overlaps the held stay
    [InlineData("2026-07-09", "2026-07-11")]
    [InlineData("2026-07-10", "2026-07-14")]
    public async Task An_own_hold_for_other_dates_is_named_so_it_can_be_offered(string from, string to)
    {
        await using var shop = await BookingShop.OpenAsync();
        var held = await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2));

        var failure = await Assert.ThrowsAsync<AppException>(
            () => shop.CheckoutAsync(BookingShop.Ann, DateOnly.Parse(from), DateOnly.Parse(to)));

        Assert.Equal(ErrorCodes.OwnHoldExists, failure.Code);
        Assert.Equal(held.BookingId, failure.BookingId);
        Assert.Single(await shop.AllAsync());
    }

    [Fact]
    public async Task An_own_hold_does_not_stop_the_same_guest_from_holding_dates_that_do_not_touch_it()
    {
        await using var shop = await BookingShop.OpenAsync();
        var held = await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2));

        var later = await shop.CheckoutAsync(BookingShop.Ann, Day.AddDays(2), Day.AddDays(4));

        Assert.NotEqual(held.BookingId, later.BookingId);
        Assert.False(later.Resumed);
    }

    [Fact]
    public async Task A_lapsed_hold_blocks_nothing_and_is_not_resumed()
    {
        await using var shop = await BookingShop.OpenAsync();
        var first = await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2));

        // At exactly the expiry the hold is over; the worker has not run.
        shop.Clock.Set(BookingShop.Now.AddMinutes(30));
        var taken = await shop.CheckoutAsync(BookingShop.Bob, Day, Day.AddDays(2));
        var again = await shop.CheckoutAsync(BookingShop.Ann, Day.AddDays(5), Day.AddDays(6));

        Assert.NotEqual(first.BookingId, taken.BookingId);
        Assert.Equal(BookingStatus.Pending, (await shop.LoadAsync(first.BookingId)).Status);
        Assert.False(again.Resumed);
        // Ann, whose own hold lapsed, cannot take the dates back from Bob.
        var failure = await Assert.ThrowsAsync<AppException>(() => shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2)));
        Assert.Equal(ErrorCodes.RoomUnavailable, failure.Code);
    }

    [Fact]
    public async Task A_hold_one_minute_before_it_lapses_still_blocks()
    {
        await using var shop = await BookingShop.OpenAsync();
        await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2));

        shop.Clock.Set(BookingShop.Now.AddMinutes(29).AddSeconds(59));

        Assert.Equal(ErrorCodes.RoomUnavailable,
            (await Assert.ThrowsAsync<AppException>(() => shop.CheckoutAsync(BookingShop.Bob, Day, Day.AddDays(2)))).Code);
    }

    [Fact]
    public async Task A_hold_that_lapses_while_a_guest_waits_for_the_lock_is_judged_at_the_moment_the_room_is_theirs()
    {
        // The clock is read after the lock (architecture 6.2): Bob waits for Ann's hold of the room and, by the time
        // the lock is his, the hold has lapsed.
        await using var shop = await BookingShop.OpenAsync();
        await shop.InsertAsync(BookingShop.Ann, Day, Day.AddDays(2), BookingStatus.Pending,
            BookingShop.Now.UtcDateTime.AddMinutes(1));
        var entered = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var holder = shop.Lock().RunAsync(shop.Room.Id, async (_, _) =>
        {
            entered.SetResult();
            await release.Task;
            return 0;
        }, Token);
        await entered.Task;

        var bob = shop.CheckoutAsync(BookingShop.Bob, Day, Day.AddDays(2));
        await Task.Delay(300, Token);
        shop.Clock.Set(BookingShop.Now.AddMinutes(2));
        release.SetResult();
        await holder;

        Assert.NotNull((await bob).PaymentUrl);
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("inactive")]
    [InlineData("hotel")]
    [InlineData("missing")]
    public async Task A_room_that_cannot_be_offered_is_not_found_and_nothing_is_saved(string why)
    {
        await using var shop = await BookingShop.OpenAsync();
        var roomId = shop.Room.Id;
        await using (var db = shop.Database.Context())
        {
            if (why == "deleted") await db.HotelRooms.ExecuteUpdateAsync(s => s.SetProperty(r => r.IsDeleted, true), Token);
            if (why == "inactive") await db.HotelRooms.ExecuteUpdateAsync(s => s.SetProperty(r => r.IsActive, false), Token);
            if (why == "hotel") await db.Hotels.ExecuteUpdateAsync(s => s.SetProperty(h => h.IsActive, false), Token);
            if (why == "missing") roomId = 9999;
        }

        var failure = await Assert.ThrowsAsync<AppException>(() => shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2), roomId: roomId));

        Assert.Equal(ErrorCodes.NotFound, failure.Code);
        Assert.Empty(await shop.AllAsync());
    }

    [Theory]
    [InlineData("2026-06-14", "2026-06-16", 1, "checkIn")]    // yesterday
    [InlineData("2026-07-10", "2026-07-10", 1, "checkOut")]   // no night
    [InlineData("2026-07-10", "2026-07-09", 1, "checkOut")]
    [InlineData("2026-07-10", "2026-08-10", 1, "checkOut")]   // 31 nights
    [InlineData("2026-07-10", "2026-07-12", 0, "guests")]
    [InlineData("2026-07-10", "2026-07-12", -1, "guests")]
    [InlineData("2026-07-10", "2026-07-12", 3, "guests")]     // the room sleeps 2
    [InlineData("0001-01-01", "2026-07-12", 1, "checkIn")]    // a body without the date
    [InlineData("2026-07-10", "0001-01-01", 1, "checkOut")]
    public async Task A_bad_stay_is_refused_naming_the_field_and_nothing_is_saved(string from, string to, int guests, string field)
    {
        await using var shop = await BookingShop.OpenAsync();

        var failure = await Assert.ThrowsAsync<AppException>(
            () => shop.CheckoutAsync(BookingShop.Ann, DateOnly.Parse(from), DateOnly.Parse(to), guests));

        Assert.Equal(ErrorCodes.ValidationFailed, failure.Code);
        Assert.Contains(field, failure.Errors!.Keys);
        Assert.Empty(await shop.AllAsync());
        Assert.Equal(0, shop.Gateway.CreateCalls);
    }

    [Theory]
    [InlineData("2026-06-15", "2026-06-16", 1)]   // today, one night
    [InlineData("2026-07-10", "2026-08-09", 2)]   // thirty nights, the most guests
    public async Task The_edges_of_a_stay_are_accepted(string from, string to, int guests)
    {
        await using var shop = await BookingShop.OpenAsync();

        Assert.NotNull((await shop.CheckoutAsync(BookingShop.Ann, DateOnly.Parse(from), DateOnly.Parse(to), guests)).PaymentUrl);
    }

    [Fact]
    public async Task Today_is_the_hotels_today_not_the_servers()
    {
        // 20:00 UTC on 15 June: the 16th in Auckland, the 15th in Pago Pago.
        await using var auckland = await BookingShop.OpenAsync(zone: "Pacific/Auckland");
        await using var pago = await BookingShop.OpenAsync(zone: "Pacific/Pago_Pago");
        var fifteenth = new DateOnly(2026, 6, 15);

        var past = await Assert.ThrowsAsync<AppException>(
            () => auckland.CheckoutAsync(BookingShop.Ann, fifteenth, fifteenth.AddDays(1)));
        Assert.Contains("checkIn", past.Errors!.Keys);
        Assert.NotNull((await auckland.CheckoutAsync(BookingShop.Ann, fifteenth.AddDays(1), fifteenth.AddDays(2))).PaymentUrl);
        Assert.NotNull((await pago.CheckoutAsync(BookingShop.Ann, fifteenth, fifteenth.AddDays(1))).PaymentUrl);
        var yesterday = await Assert.ThrowsAsync<AppException>(
            () => pago.CheckoutAsync(BookingShop.Bob, fifteenth.AddDays(-1), fifteenth));
        Assert.Contains("checkIn", yesterday.Errors!.Keys);
    }

    [Fact]
    public async Task Midnight_in_the_hotels_zone_moves_the_day_with_the_clock()
    {
        await using var shop = await BookingShop.OpenAsync(zone: "Pacific/Auckland");
        var sixteenth = new DateOnly(2026, 6, 16);
        Assert.NotNull((await shop.CheckoutAsync(BookingShop.Ann, sixteenth, sixteenth.AddDays(1))).PaymentUrl);

        // 12:00 UTC on the 16th is midnight on the 17th in Auckland (UTC+12).
        shop.Clock.Set(new DateTimeOffset(2026, 6, 16, 12, 0, 0, TimeSpan.Zero));

        var failure = await Assert.ThrowsAsync<AppException>(
            () => shop.CheckoutAsync(BookingShop.Bob, sixteenth, sixteenth.AddDays(1)));
        Assert.Contains("checkIn", failure.Errors!.Keys);
    }

    [Fact]
    public async Task Only_guest_roles_book_and_nothing_is_saved_for_anyone_else()
    {
        await using var shop = await BookingShop.OpenAsync();

        var admin = await Assert.ThrowsAsync<AppException>(
            () => shop.CheckoutAsync(CatalogData.Admin, Day, Day.AddDays(1)));

        Assert.Equal(ErrorCodes.Forbidden, admin.Code);
        Assert.Empty(await shop.AllAsync());
    }

    [Fact]
    public async Task A_change_of_rate_tax_or_window_after_the_hold_does_not_change_the_booking()
    {
        await using var shop = await BookingShop.OpenAsync(tax: 10, rate: 100);
        var held = await shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2));

        await using (var db = shop.Database.Context())
        {
            await db.HotelRooms.ExecuteUpdateAsync(s => s.SetProperty(r => r.RegularRate, 500m), Token);
            await db.Hotels.ExecuteUpdateAsync(s => s.SetProperty(h => h.TaxPercent, 20m).SetProperty(h => h.CancellationWindowDays, 9), Token);
        }

        var stored = await shop.LoadAsync(held.BookingId);
        Assert.Equal((100m, 10m, 220m, 2), (stored.NightlyRate, stored.TaxPercent, stored.Total, stored.CancellationWindowDays));
    }
}
