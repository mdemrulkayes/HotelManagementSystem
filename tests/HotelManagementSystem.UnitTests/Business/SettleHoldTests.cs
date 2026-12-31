using Business.Payments;
using Business.Shared;
using DataAccess.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using HotelManagementSystem.Api.Workers;
using BookingStatus = DataAccess.Data.BookingStatus;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>The hold worker's work (architecture 6.5) and the worker itself, against a real SQL Server.</summary>
public sealed class SettleHoldTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static readonly DateOnly Day = BookingShop.Day10;
    private static DateTime Now => BookingShop.Now.UtcDateTime;

    [Fact]
    public async Task A_lapsed_unpaid_hold_is_expired_with_its_session_and_settled()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending, PaymentShop.Lapsed);

        Assert.Equal(SettleOutcome.Settled, await shop.Settle().HandleAsync(id, Token));

        var booking = await shop.Shop.LoadAsync(id);
        Assert.Equal(BookingStatus.Expired, booking.Status);
        Assert.NotNull(booking.PaymentSettledUtc);
        Assert.Null(booking.CheckoutUrl);
        Assert.Null(booking.PaymentReceivedUtc);
        Assert.Equal(SessionState.Expired, shop.Gateway.StateOf(session));
        Assert.Equal(SettleOutcome.NotDue, await shop.Settle().HandleAsync(id, Token));
    }

    [Fact]
    public async Task A_live_hold_is_not_touched()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);

        Assert.Equal(SettleOutcome.NotDue, await shop.Settle().HandleAsync(id, Token));

        Assert.Equal(BookingStatus.Pending, (await shop.Shop.LoadAsync(id)).Status);
        Assert.Equal(SessionState.Open, shop.Gateway.StateOf(session));
        Assert.Empty(await shop.Settle().DueAsync(0, 10, Token));
    }

    [Fact]
    public async Task A_payment_the_webhook_never_delivered_is_found_after_the_hold_ends()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending, PaymentShop.Lapsed);
        Assert.True(shop.Gateway.Pay(session));

        Assert.Equal(SettleOutcome.Settled, await shop.Settle().HandleAsync(id, Token));

        var booking = await shop.Shop.LoadAsync(id);
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.NotNull(booking.PaymentReceivedUtc);
    }

    [Fact]
    public async Task A_payment_found_for_expired_dates_that_are_taken_starts_a_refund()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending, PaymentShop.Lapsed);
        Assert.True(shop.Gateway.Pay(session));
        await shop.Shop.InsertAsync(BookingShop.Bob, Day, Day.AddDays(2), BookingStatus.Confirmed);

        await shop.Settle().HandleAsync(id, Token);

        var booking = await shop.Shop.LoadAsync(id);
        Assert.Equal((BookingStatus.Expired, RefundState.Pending), (booking.Status, booking.RefundState));
    }

    [Fact]
    public async Task An_unreachable_provider_leaves_the_booking_for_the_next_round_and_never_settles()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending, PaymentShop.Lapsed);
        shop.Gateway.Down = true;

        Assert.Equal(SettleOutcome.TryLater, await shop.Settle().HandleAsync(id, Token));
        var booking = await shop.Shop.LoadAsync(id);
        Assert.Equal(BookingStatus.Expired, booking.Status);   // no longer blocks, as BookingRules.Blocks already said
        Assert.Null(booking.PaymentSettledUtc);
        Assert.Equal([id], await shop.Settle().DueAsync(0, 10, Token));

        // Money arrives meanwhile, and the next round finds it.
        shop.Gateway.Down = false;
        Assert.True(shop.Gateway.Pay(session));
        await shop.Settle().HandleAsync(id, Token);
        Assert.Equal(BookingStatus.Confirmed, (await shop.Shop.LoadAsync(id)).Status);
    }

    [Fact]
    public async Task A_booking_without_a_session_is_settled_only_after_the_hold_plus_five_minutes()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var hold = Now.AddMinutes(-2);   // lapsed two minutes ago
        var id = await shop.Shop.InsertAsync(BookingShop.Ann, Day, Day.AddDays(2), BookingStatus.Pending, hold);

        // Lapsed: it stops holding, but could still have an unknown session for 5 minutes.
        Assert.Equal(SettleOutcome.Settled, await shop.Settle().HandleAsync(id, Token));
        var booking = await shop.Shop.LoadAsync(id);
        Assert.Equal(BookingStatus.Expired, booking.Status);
        Assert.Null(booking.PaymentSettledUtc);
        Assert.Empty(await shop.Settle().DueAsync(0, 10, Token));
        Assert.Equal(SettleOutcome.NotDue, await shop.Settle().HandleAsync(id, Token));

        shop.Shop.Clock.Set(BookingShop.Now.AddSeconds(179));
        Assert.Equal(SettleOutcome.NotDue, await shop.Settle().HandleAsync(id, Token));
        shop.Shop.Clock.Set(BookingShop.Now.AddSeconds(181));
        Assert.Equal([id], await shop.Settle().DueAsync(0, 10, Token));
        Assert.Equal(SettleOutcome.Settled, await shop.Settle().HandleAsync(id, Token));
        Assert.NotNull((await shop.Shop.LoadAsync(id)).PaymentSettledUtc);
        Assert.Single((await shop.Shop.LoadAsync(id)).StatusChanges);
    }

    [Fact]
    public async Task Due_bookings_come_in_batches_after_a_cursor_and_paid_or_settled_ones_are_skipped()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var ids = new List<int>();
        for (var i = 0; i < 5; i++)
            ids.Add((await shop.BookingAsync(BookingStatus.Pending, PaymentShop.Lapsed, Day.AddDays(i * 4))).Id);
        var (confirmed, _) = await shop.BookingAsync(BookingStatus.Confirmed, checkIn: Day.AddDays(40));
        await shop.SetAsync(confirmed, b => b.PaymentReceivedUtc = Now);

        var first = await shop.Settle().DueAsync(0, 2, Token);
        var next = await shop.Settle().DueAsync(first[^1], 10, Token);

        Assert.Equal(ids[..2], first);
        Assert.Equal(ids[2..], next);
    }

    [Fact]
    public async Task The_worker_round_survives_a_failing_booking_and_settles_the_others()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (bad, badSession) = await shop.BookingAsync(BookingStatus.Pending, PaymentShop.Lapsed);
        var (good, goodSession) = await shop.BookingAsync(BookingStatus.Pending, PaymentShop.Lapsed, Day.AddDays(4));
        shop.Gateway.FailFor = id => id == badSession ? new InvalidOperationException("boom") : null;
        var worker = Worker(shop);

        await worker.RunOnceAsync(Token);

        Assert.Equal(BookingStatus.Pending, (await shop.Shop.LoadAsync(bad)).Status);
        Assert.Equal(BookingStatus.Expired, (await shop.Shop.LoadAsync(good)).Status);
        Assert.Equal(SessionState.Expired, shop.Gateway.StateOf(goodSession));
    }

    [Fact]
    public async Task The_worker_round_survives_a_database_that_fails_and_cancellation_stops_it_cleanly()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var services = new ServiceCollection();
        services.AddScoped(_ => new SettleHold(shop.Gateway, new BrokenFactory(), shop.Process(), new ReleaseHold(shop.Shop.Lock()),
            shop.Shop.Time, NullLogger<SettleHold>.Instance));
        await using var provider = services.BuildServiceProvider();
        var worker = new HoldWorker(provider.GetRequiredService<IServiceScopeFactory>(), shop.Shop.Time,
            NullLogger<HoldWorker>.Instance);

        await worker.RunOnceAsync(Token);   // logs, does not throw

        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await worker.StartAsync(cancelled.Token);
        await worker.StopAsync(Token);       // clean stop, no exception
        await worker.StopAsync(Token);
    }

    private static HoldWorker Worker(PaymentShop shop)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => shop.Settle());
        var provider = services.BuildServiceProvider();
        return new HoldWorker(provider.GetRequiredService<IServiceScopeFactory>(), shop.Shop.Time, NullLogger<HoldWorker>.Instance);
    }

    private sealed class BrokenFactory : Microsoft.EntityFrameworkCore.IDbContextFactory<CoreDbContext>
    {
        public CoreDbContext CreateDbContext() => throw new InvalidOperationException("database down");
    }
}
