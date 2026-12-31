using Business.Shared;
using Common.Contracts.Reviews;
using Common.Contracts.Shared;
using HotelManagementSystem.UnitTests.Business;
using BookingStatus = DataAccess.Data.BookingStatus;
using Contract = Common.Contracts.Bookings;

namespace HotelManagementSystem.UnitTests.Reviews;

/// <summary>AddReview (E15), ListRoomReviews (E8) and the ratings, on a real database (AC-RV-01 to AC-RV-03).</summary>
public sealed class ReviewServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Task<AppException> RefusedAsync(Func<Task> action) => Assert.ThrowsAsync<AppException>(action);

    [Fact]
    public async Task The_guest_of_a_checked_out_stay_reviews_it_and_the_room_stay_and_name_come_from_the_booking()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var booking = await shop.StayAsync(guestName: "  Ann Marie Guest ");
        const string typed = "  <b>Great</b> & \"quiet\" <script>alert(1)</script>  ";

        var item = await shop.Add().HandleAsync(ReviewShop.Ann, booking, new ReviewRequest(4, typed), Token);

        Assert.Equal(("Ann", 4, typed), (item.FirstName, item.Stars, item.Text));
        Assert.Equal(DateTimeKind.Utc, item.Date.Kind);
        var stored = Assert.Single(await shop.StoredAsync());
        Assert.Equal((booking, shop.Shop.Shop.Room.Id, "Ann", 4, typed, false, null),
            (stored.BookingId, stored.RoomId, stored.FirstName, stored.Stars, stored.Text, stored.IsHidden, stored.HiddenByUserId));
        Assert.Equal(BookingShop.Now.UtcDateTime, stored.CreatedUtc);
    }

    [Theory]
    [InlineData(BookingStatus.Pending)]
    [InlineData(BookingStatus.Confirmed)]
    [InlineData(BookingStatus.CheckedIn)]
    [InlineData(BookingStatus.Cancelled)]
    [InlineData(BookingStatus.Expired)]
    public async Task Only_a_checked_out_stay_can_be_reviewed(BookingStatus status)
    {
        await using var shop = await ReviewShop.OpenAsync();
        var booking = await shop.StayAsync(status);

        var failure = await RefusedAsync(() => shop.Add().HandleAsync(ReviewShop.Ann, booking, new ReviewRequest(5, "Nice"), Token));

        Assert.Equal(ErrorCodes.NotAllowed, failure.Code);
        Assert.NotNull(failure.CurrentStatus);
        Assert.Empty(await shop.StoredAsync());
    }

    [Fact]
    public async Task Another_guests_or_an_unknown_booking_is_not_found_and_nothing_is_written()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var theirs = await shop.StayAsync(owner: ReviewShop.Bob);
        var request = new ReviewRequest(5, "Nice");

        var other = await RefusedAsync(() => shop.Add().HandleAsync(ReviewShop.Ann, theirs, request, Token));
        var unknown = await RefusedAsync(() => shop.Add().HandleAsync(ReviewShop.Ann, 999, request, Token));
        // Not found even before the values are checked, so a stranger learns nothing.
        var invalid = await RefusedAsync(() => shop.Add().HandleAsync(ReviewShop.Ann, theirs, new ReviewRequest(0, ""), Token));

        Assert.All([other, unknown, invalid], f => Assert.Equal(ErrorCodes.NotFound, f.Code));
        Assert.Empty(await shop.StoredAsync());
    }

    [Fact]
    public async Task A_stay_is_reviewed_once()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var booking = await shop.StayAsync();
        await shop.Add().HandleAsync(ReviewShop.Ann, booking, new ReviewRequest(5, "First"), Token);

        var failure = await RefusedAsync(() => shop.Add().HandleAsync(ReviewShop.Ann, booking, new ReviewRequest(1, "Second"), Token));

        Assert.Equal(ErrorCodes.AlreadyReviewed, failure.Code);
        Assert.Equal("First", Assert.Single(await shop.StoredAsync()).Text);
    }

    [Fact]
    public async Task Two_posts_at_once_give_one_review_and_already_reviewed_for_the_other()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var booking = await shop.StayAsync();
        // The other post is stored after this one has checked and before it saves: the unique key must decide.
        var rival = new BeforeSave(async () =>
            await shop.Add().HandleAsync(ReviewShop.Ann, booking, new ReviewRequest(2, "Rival"), Token));

        var failure = await RefusedAsync(() => shop.Add(rival).HandleAsync(ReviewShop.Ann, booking, new ReviewRequest(5, "Mine"), Token));

        Assert.Equal(ErrorCodes.AlreadyReviewed, failure.Code);
        Assert.Equal("Rival", Assert.Single(await shop.StoredAsync()).Text);
    }

    [Fact]
    public async Task Really_parallel_posts_leave_one_review()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var booking = await shop.StayAsync();

        var results = await Task.WhenAll(Enumerable.Range(1, 6).Select(async i =>
        {
            try
            {
                await shop.Add().HandleAsync(ReviewShop.Ann, booking, new ReviewRequest(5, $"Post {i}"), Token);
                return null;
            }
            catch (AppException e)
            {
                return e.Code;
            }
        }));

        Assert.Single(results, r => r is null);
        Assert.All(results.Where(r => r is not null), r => Assert.Equal(ErrorCodes.AlreadyReviewed, r));
        Assert.Single(await shop.StoredAsync());
    }

    [Theory]
    [InlineData(0, "Fine", "stars")]
    [InlineData(6, "Fine", "stars")]
    [InlineData(3, "", "text")]
    [InlineData(3, "   \t ", "text")]
    [InlineData(3, null, "text")]
    public async Task Invalid_values_are_refused_on_their_field(int stars, string? text, string field)
    {
        await using var shop = await ReviewShop.OpenAsync();
        var booking = await shop.StayAsync();

        var failure = await RefusedAsync(() => shop.Add().HandleAsync(ReviewShop.Ann, booking, new ReviewRequest(stars, text!), Token));

        Assert.Equal(ErrorCodes.ValidationFailed, failure.Code);
        Assert.True(failure.Errors!.ContainsKey(field));
        Assert.Empty(await shop.StoredAsync());
    }

    [Fact]
    public async Task Text_of_1000_characters_is_allowed_and_1001_is_not_and_both_stars_ends_work()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var first = await shop.StayAsync();
        var second = await shop.StayAsync();

        var long1 = await RefusedAsync(() => shop.Add().HandleAsync(ReviewShop.Ann, first, new ReviewRequest(5, new string('x', 1001)), Token));
        await shop.Add().HandleAsync(ReviewShop.Ann, first, new ReviewRequest(1, new string('x', 1000)), Token);
        await shop.Add().HandleAsync(ReviewShop.Ann, second, new ReviewRequest(5, "a"), Token);

        Assert.True(long1.Errors!.ContainsKey("text"));
        Assert.Equal([1, 5], (await shop.StoredAsync()).Select(r => r.Stars));
    }

    [Theory]
    [InlineData("Ann Guest", "Ann")]
    [InlineData("Ann", "Ann")]
    [InlineData("ann@example.test", "Guest")]
    [InlineData("", "Guest")]
    [InlineData("   ", "Guest")]
    public async Task Only_the_first_name_is_kept_and_an_address_is_never_a_name(string guest, string expected)
    {
        await using var shop = await ReviewShop.OpenAsync();
        var booking = await shop.StayAsync(guestName: guest);

        var item = await shop.Add().HandleAsync(ReviewShop.Ann, booking, new ReviewRequest(5, "Nice"), Token);

        Assert.Equal(expected, item.FirstName);
    }

    [Fact]
    public async Task A_very_long_first_name_is_cut_to_fit()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var booking = await shop.StayAsync(guestName: new string('A', 250) + " Guest");

        var item = await shop.Add().HandleAsync(ReviewShop.Ann, booking, new ReviewRequest(5, "Nice"), Token);

        Assert.Equal(100, item.FirstName.Length);
    }

    [Fact]
    public async Task Only_a_guest_may_review_an_admin_alone_may_not_and_a_developer_may()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var booking = await shop.StayAsync();
        var request = new ReviewRequest(5, "Nice");

        var failure = await RefusedAsync(() => shop.Add().HandleAsync(ReviewShop.Admin, booking, request, Token));
        var nobody = await RefusedAsync(() => shop.Add().HandleAsync(CatalogData.Person("x"), booking, request, Token));

        Assert.Equal(ErrorCodes.Forbidden, failure.Code);
        Assert.Equal(ErrorCodes.Forbidden, nobody.Code);
        Assert.Empty(await shop.StoredAsync());

        await shop.Shop.Shop.UserAsync(CatalogData.Developer);
        var own = await shop.StayAsync(owner: CatalogData.Developer);
        Assert.Equal(5, (await shop.Add().HandleAsync(CatalogData.Developer, own, request, Token)).Stars);
    }

    [Fact]
    public async Task A_room_lists_its_visible_reviews_newest_first_with_the_rating_and_hides_the_others()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var day = BookingShop.Now.UtcDateTime;
        await shop.ReviewAsync(await shop.StayAsync(), 5, "Old", at: day.AddDays(-2));
        await shop.ReviewAsync(await shop.StayAsync(), 4, "Newer", at: day.AddDays(-1));
        await shop.ReviewAsync(await shop.StayAsync(), 4, "Newest", at: day);
        await shop.ReviewAsync(await shop.StayAsync(), 1, "Hidden", hidden: true, at: day.AddDays(1));

        var reviews = await shop.List().HandleAsync(shop.Shop.Shop.Room.Id, 1, Token);

        Assert.Equal("Sea view", reviews.RoomName);
        Assert.Equal(["Newest", "Newer", "Old"], reviews.Reviews.Items.Select(r => r.Text));
        Assert.Equal(3, reviews.ReviewCount);
        Assert.Equal(4.3m, reviews.AverageRating);   // 13 / 3 = 4.33
        Assert.Equal((1, 10, 3), (reviews.Reviews.Page, reviews.Reviews.PageSize, reviews.Reviews.TotalCount));
        Assert.DoesNotContain("Hidden", reviews.Reviews.Items.Select(r => r.Text));
    }

    [Fact]
    public async Task The_average_rounds_half_up_to_one_decimal()
    {
        await using var shop = await ReviewShop.OpenAsync();
        await shop.ReviewAsync(await shop.StayAsync(), 5);
        await shop.ReviewAsync(await shop.StayAsync(), 4);

        var reviews = await shop.List().HandleAsync(shop.Shop.Shop.Room.Id, 1, Token);

        Assert.Equal(4.5m, reviews.AverageRating);
    }

    [Fact]
    public async Task A_room_without_reviews_has_no_rating_and_an_empty_page()
    {
        await using var shop = await ReviewShop.OpenAsync();

        var reviews = await shop.List().HandleAsync(shop.Shop.Shop.Room.Id, 1, Token);

        Assert.Null(reviews.AverageRating);
        Assert.Equal(0, reviews.ReviewCount);
        Assert.Empty(reviews.Reviews.Items);
    }

    [Fact]
    public async Task Reviews_are_paged_by_10_and_a_page_past_the_end_is_empty()
    {
        await using var shop = await ReviewShop.OpenAsync();
        for (var i = 0; i < 12; i++)
            await shop.ReviewAsync(await shop.StayAsync(), 3, $"R{i}", at: BookingShop.Now.UtcDateTime.AddMinutes(i));

        var one = await shop.List().HandleAsync(shop.Shop.Shop.Room.Id, 1, Token);
        var two = await shop.List().HandleAsync(shop.Shop.Shop.Room.Id, 2, Token);
        var past = await shop.List().HandleAsync(shop.Shop.Shop.Room.Id, 9, Token);

        Assert.Equal((10, 2, 12), (one.Reviews.Items.Count, two.Reviews.Items.Count, one.ReviewCount));
        Assert.Empty(past.Reviews.Items);
        Assert.Equal(12, past.Reviews.TotalCount);
        Assert.Equal("R11", one.Reviews.Items[0].Text);
        var failure = await RefusedAsync(() => shop.List().HandleAsync(shop.Shop.Shop.Room.Id, 0, Token));
        Assert.Equal(ErrorCodes.ValidationFailed, failure.Code);
    }

    [Fact]
    public async Task An_unknown_inactive_or_deleted_room_or_an_inactive_hotel_has_no_reviews_page()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var type = shop.Shop.Shop.Type;
        var off = await CatalogData.RoomAsync(shop.Database, shop.Shop.Shop.Hotel, type, "Off", active: false);
        var gone = await CatalogData.RoomAsync(shop.Database, shop.Shop.Shop.Hotel, type, "Gone", deleted: true);
        var closed = await CatalogData.HotelAsync(shop.Database, "Closed", active: false);
        var inClosed = await CatalogData.RoomAsync(shop.Database, closed, type, "Inside");

        foreach (var id in new[] { 999, off.Id, gone.Id, inClosed.Id })
            Assert.Equal(ErrorCodes.NotFound, (await RefusedAsync(() => shop.List().HandleAsync(id, 1, Token))).Code);
    }

    [Fact]
    public async Task Reviews_of_another_room_are_not_mixed_in()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var other = await shop.Shop.Shop.RoomAsync("Garden");
        await shop.ReviewAsync(await shop.StayAsync(roomId: other.Id), 1, "Elsewhere");
        await shop.ReviewAsync(await shop.StayAsync(), 5, "Here");

        var reviews = await shop.List().HandleAsync(shop.Shop.Shop.Room.Id, 1, Token);

        Assert.Equal(["Here"], reviews.Reviews.Items.Select(r => r.Text));
        Assert.Equal(5m, reviews.AverageRating);
    }

    [Fact]
    public async Task Search_and_the_room_page_show_the_rating_of_visible_reviews_only()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var quiet = await shop.Shop.Shop.RoomAsync("Quiet", rate: 200);
        await shop.ReviewAsync(await shop.StayAsync(), 5);
        await shop.ReviewAsync(await shop.StayAsync(), 4);
        await shop.ReviewAsync(await shop.StayAsync(), 1, hidden: true);

        var found = (await shop.Shop.Shop.Search().HandleAsync(new Common.Contracts.Rooms.RoomSearch(BookingShop.Day10, BookingShop.Day10.AddDays(2), 1, null, null, null, null), Token))
            .Rooms.Items;
        var rated = found.Single(r => r.RoomId == shop.Shop.Shop.Room.Id);
        var unrated = found.Single(r => r.RoomId == quiet.Id);

        Assert.Equal((4.5m, 2), (rated.AverageRating, rated.ReviewCount));
        Assert.Equal((null, 0), (unrated.AverageRating, unrated.ReviewCount));

        var details = await new global::Business.Rooms.GetRoom(shop.Database.Factory(), new HotelClock(shop.Clock),
            new CatalogData.Images(shop.Database).Store).HandleAsync(ReviewShop.Ann, shop.Shop.Shop.Room.Id, Token);
        Assert.Equal((4.5m, 2), (details.AverageRating, details.ReviewCount));
    }

    [Fact]
    public async Task My_bookings_say_whether_a_stay_can_be_reviewed_and_the_stars_given()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var open = await shop.StayAsync();
        var done = await shop.StayAsync();
        var confirmed = await shop.StayAsync(BookingStatus.Confirmed);
        var cancelled = await shop.StayAsync(BookingStatus.Cancelled);
        await shop.Add().HandleAsync(ReviewShop.Ann, done, new ReviewRequest(3, "Fine"), Token);

        var list = (await shop.Shop.List().HandleAsync(ReviewShop.Ann, 1, Token)).Items.ToDictionary(b => b.BookingId);

        Assert.Equal((true, null, null), (list[open].CanReview, list[open].ReviewBlockedReason, list[open].ReviewStars));
        Assert.Equal((false, ReviewRules.AlreadyReviewed, 3), (list[done].CanReview, list[done].ReviewBlockedReason, list[done].ReviewStars));
        Assert.Equal((false, ReviewRules.AfterCheckOut, null), (list[confirmed].CanReview, list[confirmed].ReviewBlockedReason, list[confirmed].ReviewStars));
        Assert.Equal((false, ReviewRules.NoStay), (list[cancelled].CanReview, list[cancelled].ReviewBlockedReason));
        var one = await shop.Shop.GetMine().HandleAsync(ReviewShop.Ann, done, Token);
        Assert.Equal(3, one.ReviewStars);
        Assert.IsType<Contract.MyBooking>(one);
        // The single booking (E11) says the same, so the review page can refuse before the form (Q1-04).
        var get = new global::Business.Bookings.GetBooking(shop.Shop.Database.Factory(), shop.Shop.Clock);
        var reviewed = await get.HandleAsync(ReviewShop.Ann, done, Token);
        var free = await get.HandleAsync(ReviewShop.Ann, open, Token);
        Assert.Equal((false, 3), (reviewed.CanReview, reviewed.ReviewStars));
        Assert.Equal((true, null), (free.CanReview, free.ReviewStars));
    }

    [Fact]
    public async Task A_guest_keeps_seeing_their_stars_after_an_admin_hides_the_review_and_cannot_post_again()
    {
        await using var shop = await ReviewShop.OpenAsync();
        var booking = await shop.StayAsync();
        var id = (await shop.Add().HandleAsync(ReviewShop.Ann, booking, new ReviewRequest(2, "Meh"), Token)).Id;
        await shop.Admins().SetHiddenAsync(ReviewShop.Admin, id, true, Token);

        var mine = await shop.Shop.GetMine().HandleAsync(ReviewShop.Ann, booking, Token);
        var again = await RefusedAsync(() => shop.Add().HandleAsync(ReviewShop.Ann, booking, new ReviewRequest(5, "Again"), Token));

        Assert.Equal((false, 2), (mine.CanReview, mine.ReviewStars));
        Assert.Equal(ErrorCodes.AlreadyReviewed, again.Code);
    }
}
