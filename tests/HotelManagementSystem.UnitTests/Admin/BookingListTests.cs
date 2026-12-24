using Bunit;
using Business.Bookings;
using Business.Shared;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorServer.Pages.Bookings;

namespace HotelManagementSystem.UnitTests.Admin;

/// <summary>A6, the list (S2-01, RF-02, TX-01).</summary>
public sealed class BookingListTests : BookingPageTestBase
{
    [Fact]
    public void Bookings_are_listed_with_guest_dates_amounts_status_and_refund_and_the_reference_is_the_link()
    {
        Bookings.Rows.AddRange([FakeBookingAdmin.Row(1042), FakeBookingAdmin.Row(1031, status: BookingStatus.Cancelled, refund: RefundState.Failed)]);

        var page = Render<BookingList>();

        var rows = page.FindAll("tbody tr");
        Assert.Equal(2, rows.Count);
        Assert.Contains("HB-001042", rows[0].TextContent);
        Assert.Contains("J Bloggs", rows[0].TextContent);
        Assert.Contains("Harbour, Sea 2", rows[0].TextContent);
        Assert.Contains("12 Jan 2027 to 15 Jan 2027", rows[0].TextContent);
        Assert.Contains("361.50 USD", rows[0].TextContent);
        Assert.Contains("36.15 USD", rows[0].TextContent);
        Assert.Contains("397.65 USD", rows[0].TextContent);
        Assert.Equal("bookings/1042", rows[0].QuerySelector("a")!.GetAttribute("href"));
        Assert.Contains("Cancelled", rows[1].TextContent);
        Assert.Contains("Refund failed", rows[1].TextContent);
        Assert.Equal("2 bookings", page.Find(".result-count").TextContent);
        Assert.Equal("user-1", Bookings.LastActor!.UserId);
    }

    [Fact]
    public void A_record_without_a_guest_name_shows_not_recorded_and_a_review_note_is_shown_under_its_row()
    {
        Bookings.Rows.AddRange([FakeBookingAdmin.Row(7, guest: ""), FakeBookingAdmin.Row(8, needsReview: true, note: "Overlaps booking 1029")]);

        var page = Render<BookingList>();

        Assert.Contains("Not recorded", page.FindAll("tbody tr")[0].TextContent);
        var review = page.Find("tr.review-row");
        Assert.Contains("Needs review:", review.TextContent);
        Assert.Contains("Overlaps booking 1029", review.TextContent);
    }

    [Fact]
    public void Filters_are_sent_to_the_service_the_count_is_announced_and_clear_filters_restores_the_list()
    {
        Bookings.Rows.AddRange([FakeBookingAdmin.Row(1), FakeBookingAdmin.Row(2, status: BookingStatus.Cancelled)]);
        Hotels.Rows.Add(new(2, "Hillside", "2 Hill", "UTC", 0, 2, true, 1, "h2"));
        var page = Render<BookingList>();

        page.Find("#filter-hotel").Change("2");
        page.Find("#filter-status").Change("Cancelled");

        Assert.Equal(2, Bookings.LastQuery!.HotelId);
        Assert.Equal(BookingStatus.Cancelled, Bookings.LastQuery.Status);
        Assert.Equal("1 booking", page.Find(".result-count").TextContent);

        page.Find("#filter-review").Change(true);
        Assert.True(Bookings.LastQuery!.NeedsReviewOnly);
        Assert.Contains("No bookings match these filters.", page.Markup);
        page.FindAll("button").Single(b => b.TextContent == "Clear filters").Click();
        Assert.Null(Bookings.LastQuery!.Status);
        Assert.False(Bookings.LastQuery.NeedsReviewOnly);
        Assert.Equal("2 bookings", page.Find(".result-count").TextContent);
    }

    [Fact]
    public void With_no_bookings_the_page_says_so()
    {
        var page = Render<BookingList>();

        Assert.Contains("No bookings yet.", page.Markup);
        Assert.Empty(page.FindAll("table"));
    }

    [Fact]
    public void A_long_list_is_paged_by_25_and_the_next_page_is_requested()
    {
        Bookings.Rows.AddRange(Enumerable.Range(1, 30).Select(i => FakeBookingAdmin.Row(i)));
        var page = Render<BookingList>();

        Assert.Equal(25, page.FindAll("tbody tr").Count);
        page.FindAll("button").Single(b => b.TextContent == "Next").Click();

        Assert.Equal(2, Bookings.LastQuery!.Page);
        Assert.Equal(5, page.FindAll("tbody tr").Count);
    }

    [Fact]
    public void A_failed_load_shows_a_reference_not_the_exception_and_try_again_loads_the_list()
    {
        Bookings.Failure = new InvalidOperationException("secret detail");

        var page = Render<BookingList>();

        Assert.Contains("Reference:", page.Markup);
        Assert.DoesNotContain("secret detail", page.Markup);
        Bookings.Failure = null;
        Bookings.Rows.Add(FakeBookingAdmin.Row(1));
        page.FindAll("button").Single(b => b.TextContent.Contains("Try again")).Click();
        Assert.Single(page.FindAll("tbody tr"));
    }

    [Fact]
    public void A_developer_gets_nothing_loaded_because_the_service_refuses_the_role()
    {
        State.SignIn(FakeState.Principal(Common.Contracts.Accounts.AppRoles.Developer));
        Bookings.Rows.Add(FakeBookingAdmin.Row(1));

        var page = Render<BookingList>();

        Assert.Empty(page.FindAll("tbody tr"));
        Assert.Null(Bookings.LastQuery);
    }
}
