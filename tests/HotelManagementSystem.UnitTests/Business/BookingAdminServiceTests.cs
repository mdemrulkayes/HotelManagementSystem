using Business.Bookings;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using Business.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using BookingStatus = DataAccess.Data.BookingStatus;
using RefundState = DataAccess.Data.RefundState;
using Contract = Common.Contracts.Bookings;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>The admin's list and details of bookings (S2-01, S2-02, RF-02, TX-01).</summary>
public sealed class BookingAdminServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly BookingListQuery All = new(null, null, false, false, 1);

    [Fact]
    public async Task The_list_shows_guest_hotel_room_dates_amounts_status_and_refund_newest_first_and_marks_migration_conflicts()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var first = await shop.AddAsync();
        var second = await shop.AddAsync(BookingStatus.Cancelled, refund: RefundState.Failed,
            tweak: b => { b.NeedsReview = true; b.ReviewNote = "Overlaps booking 1"; });

        var page = await shop.Admins().ListAsync(LifecycleShop.Admin, All, Token);

        Assert.Equal([second, first], page.Items.Select(b => b.Id));
        var row = page.Items[0];
        Assert.Equal(("Ann Guest", "Grand", "Sea view", Contract.BookingStatus.Cancelled, Contract.RefundState.Failed, true, "Overlaps booking 1"),
            (row.GuestName, row.HotelName, row.RoomName, row.Status, row.RefundState, row.NeedsReview, row.ReviewNote));
        Assert.Equal((200m, 20m, 220m), (row.Subtotal, row.Tax, row.Total));
        Assert.Equal(BookingRules.Reference(second), row.Reference);
        Assert.Equal((new DateOnly(2026, 6, 25), new DateOnly(2026, 6, 27)), (row.CheckIn, row.CheckOut));
    }

    [Fact]
    public async Task Filters_sorting_and_paging_run_in_the_database()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var other = await shop.Shop.RoomAsync("Other");
        var secondHotelId = 0;
        await using (var db = shop.Database.Context())
        {
            var hotel = new Hotel { Name = "Second", NormalizedName = "SECOND", Address = "2 St", TimeZoneId = "Etc/UTC" };
            db.Hotels.Add(hotel);
            await db.SaveChangesAsync(Token);
            secondHotelId = hotel.Id;
            await db.HotelRooms.Where(r => r.Id == other.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.HotelId, hotel.Id), Token);
        }

        for (var i = 0; i < 27; i++)
            await shop.AddAsync();
        var elsewhere = await shop.AddAsync(roomId: other.Id);
        var cancelled = await shop.AddAsync(BookingStatus.CheckedIn);
        var review = await shop.AddAsync(tweak: b => b.NeedsReview = true);
        var service = shop.Admins();

        var page1 = await service.ListAsync(LifecycleShop.Admin, All, Token);
        var page2 = await service.ListAsync(LifecycleShop.Admin, All with { Page = 2 }, Token);
        var hotel2 = await service.ListAsync(LifecycleShop.Admin, All with { HotelId = secondHotelId }, Token);
        var checkedIn = await service.ListAsync(LifecycleShop.Admin, All with { Status = Contract.BookingStatus.CheckedIn }, Token);
        var needs = await service.ListAsync(LifecycleShop.Admin, All with { NeedsReviewOnly = true }, Token);
        var past = await service.ListAsync(LifecycleShop.Admin, All with { Page = 9 }, Token);

        Assert.Equal((25, 5, 30), (page1.Items.Count, page2.Items.Count, page1.TotalCount));
        Assert.Equal(page1.Items.Select(b => b.Id).OrderByDescending(x => x), page1.Items.Select(b => b.Id));
        Assert.Equal([elsewhere], hotel2.Items.Select(b => b.Id));
        Assert.Equal([cancelled], checkedIn.Items.Select(b => b.Id));
        Assert.Equal([review], needs.Items.Select(b => b.Id));
        Assert.Empty(past.Items);
        Assert.Equal(30, past.TotalCount);
        Assert.Equal(ErrorCodes.ValidationFailed, (await Assert.ThrowsAsync<AppException>(() =>
            service.ListAsync(LifecycleShop.Admin, All with { Page = 0 }, Token))).Code);
    }

    [Fact]
    public async Task The_status_filter_matches_what_people_see_so_a_lapsed_hold_is_expired_not_pending()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var live = await shop.AddAsync(BookingStatus.Pending);
        var lapsed = await shop.AddAsync(BookingStatus.Pending, tweak: b => b.HoldExpiresUtc = BookingShop.Now.UtcDateTime.AddMinutes(-1));
        var noHold = await shop.AddAsync(BookingStatus.Pending, tweak: b => b.HoldExpiresUtc = null);
        var expired = await shop.AddAsync(BookingStatus.Expired);
        var service = shop.Admins();

        var pending = await service.ListAsync(LifecycleShop.Admin, All with { Status = Contract.BookingStatus.Pending }, Token);
        var gone = await service.ListAsync(LifecycleShop.Admin, All with { Status = Contract.BookingStatus.Expired }, Token);
        var everything = await service.ListAsync(LifecycleShop.Admin, All, Token);

        Assert.Equal([live], pending.Items.Select(b => b.Id));
        Assert.Equal([expired, noHold, lapsed], gone.Items.Select(b => b.Id));
        Assert.All(everything.Items.Where(b => b.Id != live), b => Assert.Equal(Contract.BookingStatus.Expired, b.Status));
    }

    [Fact]
    public async Task The_detail_has_the_guest_folio_references_history_and_what_may_be_done_at_the_hotels_date()
    {
        await using var shop = await LifecycleShop.OpenAsync("Pacific/Auckland");
        await using (var db = shop.Database.Context())
            await db.Users.Where(u => u.Id == BookingShop.Ann.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.PhoneNumber, "+64 21 555 0100"), Token);
        var id = await shop.AddAsync(checkIn: new DateOnly(2026, 6, 16));
        await shop.CheckIn().HandleAsync(LifecycleShop.Admin, id, await shop.VersionAsync(id), Token);

        var detail = await shop.Admins().GetAsync(LifecycleShop.Admin, id, Token);

        Assert.Equal(("ann@example.test", "+64 21 555 0100", 2, 100m, 10m, 2), (detail.GuestEmail, detail.GuestPhone, detail.Guests,
            detail.NightlyRate, detail.TaxPercent, detail.CancellationWindowDays));
        Assert.Equal(new DateOnly(2026, 6, 16), detail.HotelToday);
        Assert.StartsWith("pi_", detail.PaymentReference);
        Assert.Equal(Contract.BookingStatus.CheckedIn, detail.Booking.Status);
        Assert.False(detail.CheckIn.Allowed);
        Assert.True(detail.CheckOut.Allowed);
        Assert.False(detail.Cancel.Allowed);
        Assert.False(detail.RetryRefund.Allowed);
        Assert.NotNull(detail.RetryRefund.BlockedReason);
        var change = Assert.Single(detail.History);
        Assert.Equal((Contract.BookingStatus.CheckedIn, null, LifecycleShop.Admin.Name), (change.Status, change.RefundState, change.Actor));
        Assert.Equal(DateTimeKind.Utc, change.At.Kind);
        Assert.Equal((EmailOutcome.NotDue, EmailOutcome.NotDue), (detail.ConfirmationEmail, detail.CancellationEmail));
        Assert.Equal(await shop.VersionAsync(id), detail.Version);
    }

    [Fact]
    public async Task An_action_returns_the_new_detail_with_a_new_version_and_the_cancel_shows_the_refund()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync();
        var before = await shop.Admins().GetAsync(LifecycleShop.Admin, id, Token);

        var after = await shop.Admins().CancelAsync(LifecycleShop.Admin, id, before.Version, Token);

        Assert.NotEqual(before.Version, after.Version);
        Assert.Equal((Contract.BookingStatus.Cancelled, Contract.RefundState.Pending), (after.Booking.Status, after.Booking.RefundState));
        Assert.False(after.Cancel.Allowed);
        Assert.Single(after.History);
        // The old version is now stale for any further action.
        Assert.Equal(ErrorCodes.StatusChanged, (await Assert.ThrowsAsync<AppException>(() =>
            shop.Admins().CheckInAsync(LifecycleShop.Admin, id, before.Version, Token))).Code);
    }

    [Fact]
    public async Task A_failed_refund_shows_its_reason_and_references_and_may_be_retried()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync(BookingStatus.Cancelled, refund: RefundState.Failed,
            tweak: b => { b.RefundFailureReason = "No payment found at Stripe"; b.RefundId = "re_1"; });

        var detail = await shop.Admins().GetAsync(LifecycleShop.Admin, id, Token);
        var retried = await shop.Admins().RetryRefundAsync(LifecycleShop.Admin, id, detail.Version, Token);

        Assert.Equal(("No payment found at Stripe", "re_1", true), (detail.RefundFailureReason, detail.RefundReference, detail.RetryRefund.Allowed));
        Assert.Equal(Contract.RefundState.Pending, retried.Booking.RefundState);
        Assert.Null(retried.RefundFailureReason);
        Assert.False(retried.RetryRefund.Allowed);
    }

    [Fact]
    public async Task A_migrated_booking_with_no_account_rate_guests_or_email_is_shown_and_safe()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddMigratedAsync(null, total: 250);

        var list = await shop.Admins().ListAsync(LifecycleShop.Admin, All, Token);
        var detail = await shop.Admins().GetAsync(LifecycleShop.Admin, id, Token);

        Assert.Single(list.Items);
        Assert.Null(detail.GuestEmail);
        Assert.Null(detail.GuestPhone);
        Assert.Null(detail.Guests);
        Assert.Null(detail.NightlyRate);
        // Paid by the old flag, with no reference: a cancel returns money, so the page must know.
        Assert.NotNull(detail.PaymentReference);
        Assert.Equal(250m, detail.Booking.Total);
        var cancelled = await shop.Admins().CancelAsync(LifecycleShop.Admin, id, detail.Version, Token);
        Assert.Equal(Contract.RefundState.Pending, cancelled.Booking.RefundState);
    }

    [Fact]
    public async Task A_booking_without_a_payment_has_no_payment_reference()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync(paid: false);

        Assert.Null((await shop.Admins().GetAsync(LifecycleShop.Admin, id, Token)).PaymentReference);
    }

    [Fact]
    public async Task An_old_booking_with_a_negative_total_and_reversed_dates_is_listed_and_cannot_be_checked_in()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddMigratedAsync(BookingShop.Ann, total: -40, checkIn: new DateOnly(2026, 6, 25), nights: -3);

        var list = await shop.Admins().ListAsync(LifecycleShop.Admin, All, Token);
        var detail = await shop.Admins().GetAsync(LifecycleShop.Admin, id, Token);
        var refused = await Assert.ThrowsAsync<AppException>(() =>
            shop.Admins().CheckInAsync(LifecycleShop.Admin, id, detail.Version, Token));

        Assert.Equal(-40m, Assert.Single(list.Items).Total);
        Assert.False(detail.CheckIn.Allowed);
        Assert.Equal(ErrorCodes.NotAllowed, refused.Code);
    }

    [Fact]
    public async Task A_missing_booking_is_not_found()
    {
        await using var shop = await LifecycleShop.OpenAsync();

        Assert.Equal(ErrorCodes.NotFound, (await Assert.ThrowsAsync<AppException>(() =>
            shop.Admins().GetAsync(LifecycleShop.Admin, 12345, Token))).Code);
    }

    [Fact]
    public async Task Every_admin_method_refuses_everyone_but_an_admin()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync(checkIn: new DateOnly(2026, 6, 15));
        var service = shop.Admins();
        var nobody = CatalogData.Person("nobody");

        foreach (var who in new[] { LifecycleShop.Developer, BookingShop.Ann, nobody })
        {
            Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(() => service.ListAsync(who, All, Token))).Code);
            Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(() => service.GetAsync(who, id, Token))).Code);
            Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(() => service.CheckInAsync(who, id, "v", Token))).Code);
            Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(() => service.CheckOutAsync(who, id, "v", Token))).Code);
            Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(() => service.CancelAsync(who, id, "v", Token))).Code);
            Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(() => service.RetryRefundAsync(who, id, "v", Token))).Code);
        }

        Assert.Equal(BookingStatus.Confirmed, (await shop.LoadAsync(id)).Status);
        Assert.NotEmpty((await service.ListAsync(LifecycleShop.Both, All, Token)).Items);
    }

    [Fact]
    public async Task Price_parts_add_up_in_the_list_and_a_zero_percent_hotel_shows_zero_tax()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        await shop.AddAsync(tweak: b => { b.TaxPercent = 0; b.Tax = 0; b.Total = b.Subtotal; });

        var row = (await shop.Admins().ListAsync(LifecycleShop.Admin, All, Token)).Items.Single();

        Assert.Equal((0m, row.Subtotal), (row.Tax, row.Total));
    }
}
