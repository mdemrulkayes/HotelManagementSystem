using Business.Shared;
using Common.Contracts.Shared;
using HotelManagementSystem.UnitTests.Business;

namespace HotelManagementSystem.UnitTests.Reviews;

/// <summary>ReviewAdminService (A7, AC-RV-03).</summary>
public sealed class ReviewAdminTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Task<AppException> RefusedAsync(Func<Task> action) => Assert.ThrowsAsync<AppException>(action);

    [Fact]
    public async Task An_admin_lists_every_review_newest_first_with_hotel_room_and_first_name()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var day = BookingShop.Now.UtcDateTime;
        await shop.ReviewAsync(await shop.StayAsync(), 5, "Old", at: day.AddDays(-1));
        await shop.ReviewAsync(await shop.StayAsync(), 2, "New <i>x</i>", hidden: true, at: day);

        var page = await shop.Admins().ListAsync(ReviewShop.Admin, null, null, 1, Token);

        Assert.Equal(["New <i>x</i>", "Old"], page.Items.Select(r => r.Text));
        var first = page.Items[0];
        Assert.Equal(("Grand", "Sea view", "Ann", 2, true), (first.HotelName, first.RoomName, first.FirstName, first.Stars, first.IsHidden));
        Assert.Equal(DateTimeKind.Utc, first.Date.Kind);
        Assert.Equal((1, 25, 2), (page.Page, page.PageSize, page.TotalCount));
    }

    [Fact]
    public async Task The_hotel_and_visibility_filters_narrow_the_list()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var other = await CatalogData.HotelAsync(shop.Database, "Hillside");
        var room = await CatalogData.RoomAsync(shop.Database, other, shop.Shop.Shop.Type, "Cabin");
        await shop.ReviewAsync(await shop.StayAsync(), 5, "Grand visible");
        await shop.ReviewAsync(await shop.StayAsync(), 5, "Grand hidden", hidden: true);
        await shop.ReviewAsync(await shop.StayAsync(roomId: room.Id), 5, "Hill visible");

        var admins = shop.Admins();

        Assert.Equal(["Hill visible"], (await admins.ListAsync(ReviewShop.Admin, other.Id, null, 1, Token)).Items.Select(r => r.Text));
        Assert.Equal(["Grand hidden"], (await admins.ListAsync(ReviewShop.Admin, shop.Shop.Shop.Hotel.Id, true, 1, Token)).Items.Select(r => r.Text));
        Assert.Equal(2, (await admins.ListAsync(ReviewShop.Admin, null, false, 1, Token)).TotalCount);
        Assert.Equal(0, (await admins.ListAsync(ReviewShop.Admin, 999, null, 1, Token)).TotalCount);
    }

    [Fact]
    public async Task The_list_is_paged_by_25_and_a_page_below_one_is_refused()
    {
        await using var shop = await ReviewShop.OpenAsync();
        for (var i = 0; i < 27; i++)
            await shop.ReviewAsync(await shop.StayAsync(), 3, $"R{i}", at: BookingShop.Now.UtcDateTime.AddMinutes(i));

        var one = await shop.Admins().ListAsync(ReviewShop.Admin, null, null, 1, Token);
        var two = await shop.Admins().ListAsync(ReviewShop.Admin, null, null, 2, Token);
        var past = await shop.Admins().ListAsync(ReviewShop.Admin, null, null, 5, Token);

        Assert.Equal((25, 2, 0), (one.Items.Count, two.Items.Count, past.Items.Count));
        Assert.Empty(one.Items.Select(r => r.Id).Intersect(two.Items.Select(r => r.Id)));
        Assert.Equal(ErrorCodes.ValidationFailed,
            (await RefusedAsync(() => shop.Admins().ListAsync(ReviewShop.Admin, null, null, 0, Token))).Code);
    }

    [Fact]
    public async Task Hiding_and_restoring_change_the_public_list_and_the_rating_and_record_who_hid_it()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var keep = await shop.ReviewAsync(await shop.StayAsync(), 5, "Keep");
        var toggled = await shop.ReviewAsync(await shop.StayAsync(), 1, "Toggled");
        var room = shop.Shop.Shop.Room.Id;

        await shop.Admins().SetHiddenAsync(ReviewShop.Admin, toggled, true, Token);

        var hidden = await shop.List().HandleAsync(room, 1, Token);
        Assert.Equal(["Keep"], hidden.Reviews.Items.Select(r => r.Text));
        Assert.Equal((5m, 1), (hidden.AverageRating, hidden.ReviewCount));
        var stored = (await shop.StoredAsync()).Single(r => r.Id == toggled);
        Assert.Equal((true, ReviewShop.Admin.UserId), (stored.IsHidden, stored.HiddenByUserId));

        await shop.Admins().SetHiddenAsync(ReviewShop.Admin, toggled, false, Token);

        var shown = await shop.List().HandleAsync(room, 1, Token);
        Assert.Equal((3m, 2), (shown.AverageRating, shown.ReviewCount));
        stored = (await shop.StoredAsync()).Single(r => r.Id == toggled);
        Assert.Equal((false, null), (stored.IsHidden, stored.HiddenByUserId));
        Assert.False((await shop.StoredAsync()).Single(r => r.Id == keep).IsHidden);
    }

    [Fact]
    public async Task Doing_the_same_change_twice_is_not_an_error_and_an_unknown_review_is_not_found()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var id = await shop.ReviewAsync(await shop.StayAsync());

        await shop.Admins().SetHiddenAsync(ReviewShop.Admin, id, true, Token);
        await shop.Admins().SetHiddenAsync(ReviewShop.Admin, id, true, Token);

        Assert.True((await shop.StoredAsync()).Single().IsHidden);
        Assert.Equal(ErrorCodes.NotFound, (await RefusedAsync(() => shop.Admins().SetHiddenAsync(ReviewShop.Admin, 999, true, Token))).Code);
    }

    [Fact]
    public async Task Only_an_admin_may_list_or_change_reviews()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var id = await shop.ReviewAsync(await shop.StayAsync());

        foreach (var other in new[] { CatalogData.Developer, CatalogData.Guest, ReviewShop.Ann, CatalogData.Person("nobody") })
        {
            Assert.Equal(ErrorCodes.Forbidden, (await RefusedAsync(() => shop.Admins().ListAsync(other, null, null, 1, Token))).Code);
            Assert.Equal(ErrorCodes.Forbidden, (await RefusedAsync(() => shop.Admins().SetHiddenAsync(other, id, true, Token))).Code);
        }

        Assert.False((await shop.StoredAsync()).Single().IsHidden);
    }

    [Fact]
    public async Task Two_admins_hiding_at_once_end_with_the_review_hidden()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var id = await shop.ReviewAsync(await shop.StayAsync());

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => shop.Admins().SetHiddenAsync(ReviewShop.Admin, id, true, Token)));

        Assert.True((await shop.StoredAsync()).Single().IsHidden);
    }
}
