using System.Net;
using Bunit;
using Common.Contracts.Bookings;
using Common.Contracts.Reviews;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorWasm.Service;
using HotelManagementSystem.BlazorWasm.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MyBookingsPage = HotelManagementSystem.BlazorWasm.Pages.Bookings.MyBookings;
using ReviewsPage = HotelManagementSystem.BlazorWasm.Pages.HotelRooms.Reviews;
using SearchPage = HotelManagementSystem.BlazorWasm.Pages.HotelRooms.Index;
using WritePage = HotelManagementSystem.BlazorWasm.Pages.Bookings.WriteReview;

namespace HotelManagementSystem.UnitTests.Guest;

/// <summary>G6, G7 and the reviews shown on G2, G3 and G5 (AC-RV-01 to 03).</summary>
public class GuestReviewTests : GuestContext
{
    private const string Post = "POST /api/bookings/7/review";

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private static BookingResult Booking(BookingStatus status = BookingStatus.CheckedOut) =>
        new(7, "HB-000007", status, RefundState.None, true, null, null, 2, "Sea View 2", "Harbour Hotel",
            new DateOnly(2027, 1, 5), new DateOnly(2027, 1, 8), 2, 3, 120.50m, 361.50m, 10m, 36.15m, 397.65m, "USD",
            CanReview: status == BookingStatus.CheckedOut);

    private static ReviewItem Item(int id = 1, string text = "Lovely stay.", int stars = 4) =>
        new(id, "Ann", stars, text, new DateTime(2027, 1, 9, 12, 0, 0, DateTimeKind.Utc));

    private static RoomReviews Room(int count, int page = 1, params ReviewItem[] items) =>
        new("Sea View 2", count == 0 ? null : 4.3m, count, new PagedResult<ReviewItem>(items, page, 10, count));

    private async Task<IRenderedComponent<WritePage>> WriteAsync(BookingStatus status = BookingStatus.CheckedOut)
    {
        await SignInAsync();
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking(status));
        Navigation.NavigateTo("/bookings/7/review");
        return Render<WritePage>(p => p.Add(x => x.Id, 7));
    }

    private static void Fill(IRenderedComponent<WritePage> page, int stars = 4, string text = "Lovely stay.")
    {
        page.WaitForElement("form");
        page.Find($"#review-stars-{stars}").Change(stars.ToString());
        page.Find("#review-text").Input(text);
    }

    [Fact]
    public async Task Form_HasNamedRadiosAndATextarea_AndCounts()
    {
        var page = await WriteAsync();

        page.WaitForElement("form");
        Assert.Equal("Your rating", page.Find("fieldset legend").TextContent);
        Assert.Equal(["1 star", "2 stars", "3 stars", "4 stars", "5 stars"],
            page.FindAll("fieldset label").Select(l => l.TextContent.Trim()));
        Assert.Equal(5, page.FindAll("fieldset input[type=radio][name=review-stars]").Count);
        Assert.Equal("1000", page.Find("textarea").GetAttribute("maxlength"));
        Assert.Contains("Sea View 2, Tue 5 Jan 2027 to Fri 8 Jan 2027", page.Markup);
        Assert.Equal("0 of 1000 characters", page.Find(".review-counter").TextContent);
        Assert.Equal("", page.Find("[role=status].visually-hidden").TextContent);

        Fill(page, 4, new string('a', 950));

        Assert.Equal("950 of 1000 characters", page.Find(".review-counter").TextContent);
        Assert.Equal("50 characters left", page.Find("[role=status].visually-hidden").TextContent);
        Assert.Equal("4 of 5", page.Find(".rating-chosen").TextContent);
        Assert.Equal(4, page.FindAll("label.star-on").Count);
    }

    [Fact]
    public async Task NothingEntered_ShowsASummaryAndFieldErrors_AndSendsNothing()
    {
        var page = await WriteAsync();
        page.WaitForElement("form");
        page.Find("#review-text").Input("   ");

        page.Find("form").Submit();

        Assert.Equal(["Choose a rating from 1 to 5 stars.", "Write your review, up to 1000 characters."],
            page.FindAll("[role=alert] li a").Select(a => a.TextContent));
        Assert.Equal("true", page.Find("textarea").GetAttribute("aria-invalid"));
        Assert.Equal("review-stars-error", page.Find("fieldset").GetAttribute("aria-describedby"));
        Assert.Equal(0, Api.CallCount(Post));
    }

    [Fact]
    public async Task Posting_SendsOnce_ThenGoesToMyBookings()
    {
        var page = await WriteAsync();
        Fill(page);
        var gate = Api.Hold(Post);
        Api.On(Post, HttpStatusCode.Created, Item());

        page.Find("form").Submit();
        page.WaitForAssertion(() => Assert.Equal("Posting...", page.Find("button[type=submit]").TextContent.Trim()));
        page.Find("form").Submit();
        gate.SetResult();

        page.WaitForAssertion(() => Assert.EndsWith("/bookings", Navigation.Uri));
        Assert.Equal(1, Api.CallCount(Post));
        Assert.Equal("""{"stars":4,"text":"Lovely stay."}""", Api.Calls.Single(c => c.Route == Post).Body);
        Assert.Equal(WritePage.PostedState, Navigation.HistoryEntryState);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, "already_reviewed", "You've already reviewed this stay.")]
    [InlineData(HttpStatusCode.Conflict, "not_allowed", "You can review after check-out.")]
    [InlineData(HttpStatusCode.NotFound, "not_found", "We couldn't find this booking.")]
    public async Task RefusedByTheServer_ReplacesTheFormWithTheReason(HttpStatusCode status, string code, string shown)
    {
        var page = await WriteAsync();
        Fill(page);
        Api.On(Post, status, new { code, detail = "x" });

        page.Find("form").Submit();

        page.WaitForAssertion(() => Assert.Equal(shown, page.Find(".empty-state h2").TextContent));
        Assert.Empty(page.FindAll("form"));
        Assert.Equal("bookings", page.Find(".empty-state a").GetAttribute("href"));
    }

    [Theory]
    [InlineData(BookingStatus.Confirmed)]
    [InlineData(BookingStatus.Cancelled)]
    [InlineData(BookingStatus.CheckedIn)]
    public async Task NotCheckedOut_HasNoForm(BookingStatus status)
    {
        var page = await WriteAsync(status);

        page.WaitForAssertion(() => Assert.Equal("You can review after check-out.", page.Find(".empty-state h2").TextContent));
        Assert.Empty(page.FindAll("form"));
    }

    [Fact]
    public async Task AnotherPersonsBooking_IsNotFound()
    {
        await SignInAsync();
        Api.On("GET /api/bookings/7", HttpStatusCode.NotFound, new { code = "not_found" });

        var page = Render<WritePage>(p => p.Add(x => x.Id, 7));

        page.WaitForAssertion(() => Assert.Equal("We couldn't find this booking.", page.Find(".empty-state h2").TextContent));
    }

    [Fact]
    public async Task ServerFailureOnPost_KeepsWhatWasTyped()
    {
        var page = await WriteAsync();
        Fill(page);
        Api.Fail(Post);

        page.Find("form").Submit();

        page.WaitForAssertion(() => Assert.Contains(ApiClient.UnreachableText, page.Find("[role=alert]").TextContent));
        Assert.Equal("Lovely stay.", page.Find("textarea").GetAttribute("value"));
        Assert.False(page.Find("button[type=submit]").HasAttribute("disabled"));
    }

    [Fact]
    public async Task MyBookings_OffersAReviewOrShowsTheStars_AndSaysPosted()
    {
        static MyBooking Row(int id, bool canReview, int? stars) =>
            new(id, $"HB-{id}", 2, "Sea View 2", "Harbour Hotel", null, new DateOnly(2027, 1, 5), new DateOnly(2027, 1, 8),
                2, 3, 120.50m, 361.50m, 10m, 36.15m, 397.65m, "USD", BookingStatus.CheckedOut, RefundState.None, true, null,
                false, new DateOnly(2027, 1, 3), null, canReview, null, stars, null);
        await SignInAsync();
        Api.On("GET /api/bookings", HttpStatusCode.OK, new PagedResult<MyBooking>([Row(7, true, null), Row(8, false, 4)], 1, 20, 2));
        Navigation.NavigateTo("/bookings", new NavigationOptions { HistoryEntryState = WritePage.PostedState });

        var page = Render<MyBookingsPage>();

        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".booking-review").Count));
        Assert.Equal("bookings/7/review", page.Find(".booking-review a").GetAttribute("href"));
        Assert.Equal("You reviewed this stay (4 of 5)", page.FindAll(".booking-review")[1].TextContent);
        Assert.Contains("Review posted.", page.Find(".banner-success").TextContent);
    }

    private IRenderedComponent<ReviewsPage> OpenReviews(string query = "")
    {
        Navigation.NavigateTo("/rooms/2/reviews" + query);
        return Render<ReviewsPage>(p => p.Add(x => x.Id, 2));
    }

    [Fact]
    public void RoomReviews_AreShownToAVisitor_AsPlainText_AndPaged()
    {
        Api.On("GET /api/rooms/2/reviews", HttpStatusCode.OK, Room(12, 1, Item(text: "<script>alert(1)</script>")));

        var page = OpenReviews();

        page.WaitForElement(".review-list");
        Assert.Equal("Reviews of Sea View 2", page.Find("h1").TextContent);
        Assert.Equal("4.3 out of 5 (12 reviews)", page.Find(".rating-text").TextContent);
        Assert.Equal("<script>alert(1)</script>", page.Find(".review-text").TextContent);
        Assert.Empty(page.FindAll("script"));
        Assert.Equal("Ann, Sat 9 Jan 2027", page.Find(".review-by").TextContent);
        Assert.Equal("Page 1 of 2", page.Find(".pagination-position").TextContent);

        page.FindAll(".pagination button")[1].Click();

        Assert.EndsWith("rooms/2/reviews?page=2", Navigation.Uri);
    }

    [Fact]
    public void RoomReviews_AskForThePageInTheAddress()
    {
        Api.On("GET /api/rooms/2/reviews", HttpStatusCode.OK, Room(12, 2, Item()));

        var page = OpenReviews("?page=2");

        page.WaitForElement(".review-list");
        Assert.Equal("/api/rooms/2/reviews?page=2", Api.Addresses.Last());
    }

    [Fact]
    public void RoomReviews_Empty()
    {
        Api.On("GET /api/rooms/2/reviews", HttpStatusCode.OK, Room(0));

        var page = OpenReviews();

        page.WaitForAssertion(() => Assert.Equal("No reviews yet.", page.Find(".empty-state h2").TextContent));
    }

    [Fact]
    public void RoomReviews_NotFound()
    {
        Api.On("GET /api/rooms/2/reviews", HttpStatusCode.NotFound, new { code = "not_found" });

        var page = OpenReviews();

        page.WaitForAssertion(() => Assert.Equal("This room isn't available.", page.Find(".empty-state h2").TextContent));
    }

    [Fact]
    public void RoomReviews_Failure_CanBeRetried()
    {
        Api.On("GET /api/rooms/2/reviews", HttpStatusCode.InternalServerError, new { referenceId = "ref-9" });
        var page = OpenReviews();
        page.WaitForAssertion(() => Assert.Contains("ref-9", page.Find("[role=alert]").TextContent));

        Api.On("GET /api/rooms/2/reviews", HttpStatusCode.OK, Room(1, 1, Item()));
        page.Find(".banner-action button").Click();

        page.WaitForElement(".review-list");
    }

    [Fact]
    public void RoomSection_FailureStaysInTheSection_AndRetries()
    {
        Api.Fail("GET /api/rooms/2/reviews");

        var section = Render<RoomReviewsSection>(p => p.Add(x => x.RoomId, 2));

        section.WaitForAssertion(() => Assert.Contains("Reviews couldn't be loaded.", section.Find("[role=alert]").TextContent));
        Api.On("GET /api/rooms/2/reviews", HttpStatusCode.OK, Room(12, 1, Item()));
        section.Find(".banner-action button").Click();
        section.WaitForElement(".review-list");
        Assert.Equal("rooms/2/reviews", section.Find("a").GetAttribute("href"));
    }

    [Fact]
    public void RoomSection_Empty()
    {
        Api.On("GET /api/rooms/2/reviews", HttpStatusCode.OK, Room(0));

        var section = Render<RoomReviewsSection>(p => p.Add(x => x.RoomId, 2));

        section.WaitForAssertion(() => Assert.Contains("No reviews yet.", section.Markup));
    }

    [Fact]
    public void SearchResults_ShowTheRatingAndTheLink_OrNoReviews()
    {
        static RoomSummary Summary(int id, decimal? rating, int count) =>
            new(id, $"Room {id}", 1, "Harbour Hotel", "Double", [], 2, null, 120.50m, 3, 361.50m, 10m, 36.15m, 397.65m, "USD",
                rating, count);
        Api.On("GET /api/search-options", HttpStatusCode.InternalServerError, "");
        Api.On("GET /api/rooms", HttpStatusCode.OK,
            new RoomSearchResult(new PagedResult<RoomSummary>([Summary(2, 4.3m, 12), Summary(3, null, 0)], 1, 20, 2), true));
        Navigation.NavigateTo("/rooms?checkIn=2027-01-20&checkOut=2027-01-23&guests=2");

        var page = Render<SearchPage>();

        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".room-row").Count));
        Assert.Equal("4.3 out of 5 (12 reviews)", page.Find(".rating-text").TextContent);
        Assert.Equal("rooms/2/reviews", page.Find(".room-text a").GetAttribute("href"));
        Assert.Contains("No reviews", page.FindAll(".room-text")[1].TextContent);
    }
}
