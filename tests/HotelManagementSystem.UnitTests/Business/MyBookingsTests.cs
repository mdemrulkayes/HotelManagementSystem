using Common.Contracts.Shared;
using DataAccess.Data;
using Business.Shared;
using BookingStatus = DataAccess.Data.BookingStatus;
using RefundState = DataAccess.Data.RefundState;
using Contract = Common.Contracts.Bookings;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>E10 and E14: the guest's own bookings (S1-01 to S1-03, RF-01).</summary>
public sealed class MyBookingsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_guest_sees_only_their_own_bookings_newest_first_with_amounts_status_and_refund()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var first = await shop.AddAsync();
        var theirs = await shop.AddAsync(owner: BookingShop.Bob);
        var second = await shop.AddAsync(BookingStatus.Cancelled, refund: RefundState.Pending);

        var page = await shop.List().HandleAsync(BookingShop.Ann, 1, Token);

        Assert.Equal([second, first], page.Items.Select(b => b.BookingId));
        Assert.DoesNotContain(page.Items, b => b.BookingId == theirs);
        Assert.Equal((1, 20, 2), (page.Page, page.PageSize, page.TotalCount));
        var one = page.Items[1];
        Assert.Equal(("Sea view", "Grand", 200m, 20m, 220m, "USD", Contract.BookingStatus.Confirmed, Contract.RefundState.None, true),
            (one.RoomName, one.HotelName, one.Subtotal, one.Tax, one.Total, one.Currency, one.Status, one.RefundState, one.PaymentReceived));
        Assert.Equal(Contract.RefundState.Pending, page.Items[0].RefundState);
        Assert.Equal(BookingRules.Reference(first), one.Reference);
        Assert.False(one.CanReview);
    }

    [Fact]
    public async Task A_guest_with_no_bookings_gets_an_empty_page_and_a_page_below_one_is_refused()
    {
        await using var shop = await LifecycleShop.OpenAsync();

        var page = await shop.List().HandleAsync(BookingShop.Ann, 1, Token);
        var past = await shop.List().HandleAsync(BookingShop.Ann, 7, Token);

        Assert.Empty(page.Items);
        Assert.Equal(0, page.TotalCount);
        Assert.Empty(past.Items);
        var refused = await Assert.ThrowsAsync<AppException>(() => shop.List().HandleAsync(BookingShop.Ann, 0, Token));
        Assert.Equal(ErrorCodes.ValidationFailed, refused.Code);
    }

    [Fact]
    public async Task The_list_is_paged_by_20_in_the_database()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        for (var i = 0; i < 23; i++)
            await shop.AddAsync(BookingStatus.Expired, paid: false);

        var one = await shop.List().HandleAsync(BookingShop.Ann, 1, Token);
        var two = await shop.List().HandleAsync(BookingShop.Ann, 2, Token);

        Assert.Equal((20, 3, 23), (one.Items.Count, two.Items.Count, one.TotalCount));
        Assert.Empty(one.Items.Select(b => b.BookingId).Intersect(two.Items.Select(b => b.BookingId)));
    }

    [Fact]
    public async Task A_hold_that_lapsed_is_shown_as_expired_before_the_worker_stores_it()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync(BookingStatus.Pending);
        shop.Clock.Set(BookingShop.Now.AddMinutes(31));

        var booking = await shop.GetMine().HandleAsync(BookingShop.Ann, id, Token);

        Assert.Equal(Contract.BookingStatus.Expired, booking.Status);
        Assert.Null(booking.HoldExpiresAt);
        Assert.False(booking.CanCancel);
    }

    [Fact]
    public async Task Someone_elses_booking_is_not_found_to_read_and_to_cancel_and_stays_untouched()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync(owner: BookingShop.Bob);

        var read = await Assert.ThrowsAsync<AppException>(() => shop.GetMine().HandleAsync(BookingShop.Ann, id, Token));
        var cancel = await Assert.ThrowsAsync<AppException>(() => shop.Cancel().HandleAsync(BookingShop.Ann, id, CancelRule.Owner, null, Token));

        Assert.Equal(ErrorCodes.NotFound, read.Code);
        Assert.Equal(ErrorCodes.NotFound, cancel.Code);
        Assert.Equal(BookingStatus.Confirmed, (await shop.LoadAsync(id)).Status);
    }

    [Fact]
    public async Task A_guest_cancels_inside_the_window_and_the_answer_shows_the_cancelled_booking_with_its_refund()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync(checkIn: new DateOnly(2026, 6, 17));   // last free day: 15 June

        await shop.Cancel().HandleAsync(BookingShop.Ann, id, CancelRule.Owner, null, Token);
        var answer = await shop.GetMine().HandleAsync(BookingShop.Ann, id, Token);

        Assert.Equal((Contract.BookingStatus.Cancelled, Contract.RefundState.Pending, false), (answer.Status, answer.RefundState, answer.CanCancel));
        var stored = await shop.LoadAsync(id);
        Assert.Equal(BookingShop.Ann.UserId, Assert.Single(stored.StatusChanges).ActorUserId);
    }

    [Fact]
    public async Task The_window_is_judged_at_the_date_of_the_hotel_not_the_server()
    {
        // 20:00 UTC on 15 June: the 16th in Auckland, the 15th in Pago Pago. Arrival 18 June, window 2: last day 16 June.
        await using var auckland = await LifecycleShop.OpenAsync("Pacific/Auckland");
        var lastDay = await auckland.AddAsync(checkIn: new DateOnly(2026, 6, 18));
        var tooLate = await auckland.AddAsync(checkIn: new DateOnly(2026, 6, 17));

        var open = await auckland.GetMine().HandleAsync(BookingShop.Ann, lastDay, Token);
        var closed = await auckland.GetMine().HandleAsync(BookingShop.Ann, tooLate, Token);

        Assert.True(open.CanCancel);
        Assert.Equal(new DateOnly(2026, 6, 16), open.CancelByDate);
        Assert.False(closed.CanCancel);
        Assert.Contains("15 Jun 2026", closed.CancelBlockedReason);
        var refused = await Assert.ThrowsAsync<AppException>(() =>
            auckland.Cancel().HandleAsync(BookingShop.Ann, tooLate, CancelRule.Owner, null, Token));
        Assert.Equal(ErrorCodes.NotAllowed, refused.Code);
        Assert.Equal(BookingStatus.Confirmed, (await auckland.LoadAsync(tooLate)).Status);

        await using var samoa = await LifecycleShop.OpenAsync("Pacific/Pago_Pago");
        var still = await samoa.AddAsync(checkIn: new DateOnly(2026, 6, 17));
        Assert.True((await samoa.GetMine().HandleAsync(BookingShop.Ann, still, Token)).CanCancel);
    }

    [Fact]
    public async Task The_window_fixed_on_the_booking_is_used_not_the_hotels_current_one()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync(checkIn: new DateOnly(2026, 6, 20), window: 10);   // last day 10 June: closed

        var booking = await shop.GetMine().HandleAsync(BookingShop.Ann, id, Token);

        Assert.False(booking.CanCancel);
        Assert.Equal(new DateOnly(2026, 6, 10), booking.CancelByDate);
    }

    [Theory]
    [InlineData(BookingStatus.Pending)]
    [InlineData(BookingStatus.CheckedIn)]
    [InlineData(BookingStatus.CheckedOut)]
    [InlineData(BookingStatus.Cancelled)]
    [InlineData(BookingStatus.Expired)]
    public async Task A_guest_cannot_cancel_a_booking_that_is_not_confirmed(BookingStatus status)
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync(status);

        var refused = await Assert.ThrowsAsync<AppException>(() =>
            shop.Cancel().HandleAsync(BookingShop.Ann, id, CancelRule.Owner, null, Token));

        Assert.Equal(ErrorCodes.NotAllowed, refused.Code);
        Assert.Contains("confirmed", refused.Message);
    }

    [Fact]
    public async Task A_person_who_is_both_guest_and_admin_gets_the_owner_rule_on_the_guest_route()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var past = await shop.AddAsync(owner: LifecycleShop.Both, checkIn: new DateOnly(2026, 6, 16));
        var others = await shop.AddAsync(owner: BookingShop.Ann);

        var late = await Assert.ThrowsAsync<AppException>(() =>
            shop.Cancel().HandleAsync(LifecycleShop.Both, past, CancelRule.Owner, null, Token));
        var notOwner = await Assert.ThrowsAsync<AppException>(() =>
            shop.Cancel().HandleAsync(LifecycleShop.Both, others, CancelRule.Owner, null, Token));

        Assert.Equal(ErrorCodes.NotAllowed, late.Code);
        Assert.Equal(ErrorCodes.NotFound, notOwner.Code);
        // The admin's own route is open to the same person.
        await shop.Admins().CancelAsync(LifecycleShop.Both, past, await shop.VersionAsync(past), Token);
        Assert.Equal(BookingStatus.Cancelled, (await shop.LoadAsync(past)).Status);
    }

    [Fact]
    public async Task The_guest_routes_need_the_user_or_developer_role()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync(owner: BookingShop.Ann);
        var adminOnly = CatalogData.Person(BookingShop.Ann.UserId, Common.Contracts.Accounts.AppRoles.Admin);
        var developer = CatalogData.Person(BookingShop.Ann.UserId, Common.Contracts.Accounts.AppRoles.Developer);

        Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(() => shop.List().HandleAsync(adminOnly, 1, Token))).Code);
        Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(() => shop.GetMine().HandleAsync(adminOnly, id, Token))).Code);
        Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(() =>
            shop.Cancel().HandleAsync(adminOnly, id, CancelRule.Owner, null, Token))).Code);
        Assert.NotNull(await shop.List().HandleAsync(developer, 1, Token));
    }

    [Fact]
    public async Task A_migrated_booking_without_a_rate_or_creation_time_is_shown_and_can_be_cancelled()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddMigratedAsync(BookingShop.Ann, total: 250);

        var booking = await shop.GetMine().HandleAsync(BookingShop.Ann, id, Token);
        await shop.Cancel().HandleAsync(BookingShop.Ann, id, CancelRule.Owner, null, Token);

        Assert.Null(booking.NightlyRate);
        Assert.Null(booking.Guests);
        Assert.Null(booking.CreatedAt);
        Assert.False(booking.PaymentReceived);
        Assert.Equal(250m, booking.Total);
        Assert.True(booking.CanCancel);
        // Paid by the old flag: it counts for the refund.
        Assert.Equal(RefundState.Pending, (await shop.LoadAsync(id)).RefundState);
    }

    [Fact]
    public async Task An_old_booking_with_reversed_dates_and_a_negative_total_is_shown_and_does_nothing_harmful()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddMigratedAsync(BookingShop.Ann, total: -40, checkIn: new DateOnly(2026, 6, 25), nights: -3);

        var booking = await shop.GetMine().HandleAsync(BookingShop.Ann, id, Token);
        var list = await shop.List().HandleAsync(BookingShop.Ann, 1, Token);

        Assert.Equal(0, booking.Nights);
        Assert.Equal(-40m, booking.Total);
        Assert.Single(list.Items);
    }

    [Fact]
    public async Task A_booking_of_a_deleted_account_has_no_owner_and_belongs_to_nobody()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddMigratedAsync(null);

        Assert.Equal(ErrorCodes.NotFound, (await Assert.ThrowsAsync<AppException>(() => shop.GetMine().HandleAsync(BookingShop.Ann, id, Token))).Code);
        Assert.Empty((await shop.List().HandleAsync(BookingShop.Ann, 1, Token)).Items);
    }
}
