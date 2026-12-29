using Business.Bookings;
using Business.Dashboard;
using Business.Shared.Emails;
using Business.Shared;
using Common.Contracts.Shared;
using DataAccess.Data;
using HotelManagementSystem.UnitTests.Business;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using BookingStatus = DataAccess.Data.BookingStatus;
using RefundState = DataAccess.Data.RefundState;

namespace HotelManagementSystem.UnitTests.Emails;

/// <summary>Where outbox rows are written and what the admin sees of them (EM-01 to EM-03).</summary>
public sealed class EmailOutboxTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<List<EmailMessage>> RowsAsync(LifecycleShop shop, int? bookingId = null)
    {
        await using var db = shop.Database.Context();
        return await db.EmailMessages.AsNoTracking().Where(e => bookingId == null || e.BookingId == bookingId).OrderBy(e => e.Id).ToListAsync(Token);
    }

    private static async Task SetAsync(LifecycleShop shop, int bookingId, EmailKind kind, EmailStatus status)
    {
        await using var db = shop.Database.Context();
        db.EmailMessages.Add(new EmailMessage { BookingId = bookingId, Kind = kind, Status = status, CreatedUtc = BookingShop.Now.UtcDateTime });
        await db.SaveChangesAsync(Token);
    }

    [Fact]
    public async Task A_cancel_by_the_guest_or_an_admin_writes_exactly_one_pending_cancellation_row_in_the_same_save()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var byGuest = await shop.AddAsync();
        var byAdmin = await shop.AddAsync();

        await shop.Cancel().HandleAsync(BookingShop.Ann, byGuest, CancelRule.Owner, null, Token);
        await shop.Cancel().HandleAsync(LifecycleShop.Admin, byAdmin, CancelRule.Admin, null, Token);

        foreach (var id in new[] { byGuest, byAdmin })
        {
            var row = Assert.Single(await RowsAsync(shop, id));
            Assert.Equal((EmailKind.Cancellation, EmailStatus.Pending, 0), (row.Kind, row.Status, row.Tries));
            Assert.Equal(BookingShop.Now.UtcDateTime, row.NextTryUtc);
            Assert.Equal(BookingShop.Now.UtcDateTime, row.CreatedUtc);
        }
    }

    [Fact]
    public async Task A_refused_or_lost_cancel_leaves_no_row_behind()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var pending = await shop.AddAsync(BookingStatus.Pending);
        var raced = await shop.AddAsync(checkIn: new DateOnly(2026, 6, 15));
        var other = new BeforeSave(() => shop.CheckIn().HandleAsync(LifecycleShop.Admin, raced, shop.VersionAsync(raced).Result, Token));

        await Assert.ThrowsAsync<AppException>(() => shop.Cancel().HandleAsync(BookingShop.Ann, pending, CancelRule.Owner, null, Token));
        await Assert.ThrowsAsync<AppException>(() => shop.Cancel(other).HandleAsync(LifecycleShop.Admin, raced, CancelRule.Admin, null, Token));

        Assert.Empty(await RowsAsync(shop));
    }

    [Fact]
    public async Task Queueing_once_adds_one_row_however_often_it_is_asked()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync();

        for (var i = 0; i < 3; i++)
        {
            await using var db = shop.Database.Context();
            var booking = await db.Bookings.SingleAsync(b => b.Id == id, Token);
            await EmailOutbox.QueueOnceAsync(db, booking, EmailKind.Confirmation, BookingShop.Now.UtcDateTime, Token);
            await db.SaveChangesAsync(Token);
        }

        Assert.Equal(EmailKind.Confirmation, Assert.Single(await RowsAsync(shop, id)).Kind);
    }

    [Fact]
    public async Task A_row_rolls_back_with_the_transaction_of_the_caller()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync();
        await using (var db = shop.Database.Context())
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Token);
            var booking = await db.Bookings.SingleAsync(b => b.Id == id, Token);
            await EmailOutbox.QueueOnceAsync(db, booking, EmailKind.Confirmation, BookingShop.Now.UtcDateTime, Token);
            await db.SaveChangesAsync(Token);
            await transaction.RollbackAsync(Token);
        }

        Assert.Empty(await RowsAsync(shop));
    }

    [Fact]
    public async Task The_detail_shows_the_outcome_of_each_message_and_no_message_is_not_due()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var none = await shop.AddAsync(BookingStatus.Pending);
        var sent = await shop.AddAsync();
        var failed = await shop.AddAsync(BookingStatus.Cancelled);
        var off = await shop.AddAsync();
        var waiting = await shop.AddAsync();
        await SetAsync(shop, sent, EmailKind.Confirmation, EmailStatus.Sent);
        await SetAsync(shop, failed, EmailKind.Confirmation, EmailStatus.Sent);
        await SetAsync(shop, failed, EmailKind.Cancellation, EmailStatus.Failed);
        await SetAsync(shop, off, EmailKind.Confirmation, EmailStatus.Off);
        await SetAsync(shop, waiting, EmailKind.Confirmation, EmailStatus.Sending);
        var service = shop.Admins();

        async Task<(EmailOutcome, EmailOutcome)> Of(int id)
        {
            var d = await service.GetAsync(LifecycleShop.Admin, id, Token);
            return (d.ConfirmationEmail, d.CancellationEmail);
        }

        Assert.Equal((EmailOutcome.NotDue, EmailOutcome.NotDue), await Of(none));
        Assert.Equal((EmailOutcome.Sent, EmailOutcome.NotDue), await Of(sent));
        Assert.Equal((EmailOutcome.Sent, EmailOutcome.Failed), await Of(failed));
        Assert.Equal((EmailOutcome.Off, EmailOutcome.NotDue), await Of(off));
        Assert.Equal((EmailOutcome.Pending, EmailOutcome.NotDue), await Of(waiting));
    }

    [Fact]
    public async Task The_failed_email_filter_keeps_only_bookings_with_a_failed_message()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var fine = await shop.AddAsync();
        var broken = await shop.AddAsync();
        var both = await shop.AddAsync();
        await SetAsync(shop, fine, EmailKind.Confirmation, EmailStatus.Sent);
        await SetAsync(shop, broken, EmailKind.Confirmation, EmailStatus.Failed);
        await SetAsync(shop, both, EmailKind.Confirmation, EmailStatus.Failed);
        await SetAsync(shop, both, EmailKind.Cancellation, EmailStatus.Failed);

        var page = await shop.Admins().ListAsync(LifecycleShop.Admin, new BookingListQuery(null, null, false, true, 1), Token);

        Assert.Equal([both, broken], page.Items.Select(b => b.Id));
        Assert.Equal(2, page.TotalCount);
    }

    [Fact]
    public async Task The_dashboard_counts_bookings_with_a_failed_email_once_each_and_says_email_is_on_or_off()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var one = await shop.AddAsync();
        var two = await shop.AddAsync();
        var fine = await shop.AddAsync();
        await SetAsync(shop, one, EmailKind.Confirmation, EmailStatus.Failed);
        await SetAsync(shop, one, EmailKind.Cancellation, EmailStatus.Failed);
        await SetAsync(shop, two, EmailKind.Confirmation, EmailStatus.Failed);
        await SetAsync(shop, fine, EmailKind.Confirmation, EmailStatus.Off);
        DashboardService Service(string? host) => new(shop.Database.Factory(), new HotelClock(shop.Clock),
            new ConfigurationBuilder().AddInMemoryCollection(host is null ? [] : [new("Email:Host", host)]).Build());

        var on = await Service("smtp.example.test").GetAsync(LifecycleShop.Admin, null, null, null, Token);
        var off = await Service(null).GetAsync(LifecycleShop.Admin, null, null, null, Token);

        Assert.Equal((true, 2), (on.EmailEnabled, on.EmailFailedCount));
        Assert.Equal((false, 2), (off.EmailEnabled, off.EmailFailedCount));
    }
}
