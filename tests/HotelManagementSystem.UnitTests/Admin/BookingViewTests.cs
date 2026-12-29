using Bunit;
using Business.Bookings;
using Business.Shared;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorServer.Pages.Bookings;
using Common.Contracts.Bookings;

namespace HotelManagementSystem.UnitTests.Admin;

/// <summary>A6, the detail and its actions (S2-02, S2-04, RF-01, RF-02, TX-01).</summary>
public sealed class BookingViewTests : BookingPageTestBase
{
    private IRenderedComponent<BookingView> Open(BookingDetail detail)
    {
        Bookings.Details[detail.Booking.Id] = detail;
        return Render<BookingView>(p => p.Add(x => x.Id, detail.Booking.Id));
    }

    private static string Buttons(IRenderedComponent<BookingView> page) =>
        string.Join("|", page.FindAll(".panel .row-actions button").Select(b => b.TextContent.Trim()));

    [Fact]
    public void The_detail_shows_guest_stay_folio_references_and_history()
    {
        var page = Open(FakeBookingAdmin.Detail());

        var text = page.Markup;
        Assert.Contains("Booking HB-001042", page.Find("h1").TextContent);
        Assert.Contains("j@example.test", text);
        Assert.Contains("+1 555 0100", text);
        Assert.Contains("12 Jan 2027 to 15 Jan 2027", text);
        Assert.Contains("120.50 USD", text);
        Assert.Contains("Tax (10 %)", text);
        Assert.Contains("397.65 USD", text);
        Assert.Contains("pi_123", text);
        Assert.Contains("2 days before check-in", text);
        var history = page.Find("section[aria-labelledby=history-heading]").TextContent;
        Assert.Contains("1 Jan 2027 09:30 UTC", history);
        Assert.Contains("Confirmed", history);
        Assert.Contains("System", history);
        // Email state needs the outbox table, so it is not shown yet.
        Assert.DoesNotContain("Email:", text);
    }

    [Fact]
    public void A_migrated_record_shows_not_recorded_for_what_it_never_had()
    {
        var detail = FakeBookingAdmin.Detail(guest: "") with { GuestEmail = null, GuestPhone = null, Guests = null, NightlyRate = null };

        var page = Open(detail);

        Assert.Equal(5, page.Markup.Split("Not recorded").Length - 1);
    }

    [Fact]
    public void Buttons_follow_the_status_and_a_blocked_one_is_disabled_with_its_reason_visible()
    {
        var page = Open(FakeBookingAdmin.Detail(status: BookingStatus.Confirmed));

        Assert.Equal("Check in|Cancel and refund", Buttons(page));
        var checkIn = page.FindAll(".panel .row-actions button")[0];
        Assert.True(checkIn.HasAttribute("disabled"));
        Assert.Equal("why-checkin", checkIn.GetAttribute("aria-describedby"));
        Assert.Equal("Check-in opens on 12 Jan 2027.", page.Find("#why-checkin").TextContent);

        Assert.Equal("Check out", Buttons(Open(FakeBookingAdmin.Detail(2, BookingStatus.CheckedIn, checkOut: FakeBookingAdmin.Yes))));
        Assert.Equal("Retry refund", Buttons(Open(FakeBookingAdmin.Detail(3, BookingStatus.Cancelled, RefundState.Failed, retry: FakeBookingAdmin.Yes))));
        foreach (var (id, status, refund) in new[] { (4, BookingStatus.Pending, RefundState.None), (5, BookingStatus.Expired, RefundState.None),
                     (6, BookingStatus.CheckedOut, RefundState.None), (7, BookingStatus.Cancelled, RefundState.Refunded), (8, BookingStatus.Cancelled, RefundState.Pending) })
        {
            var closed = Open(FakeBookingAdmin.Detail(id, status, refund));
            Assert.Equal("", Buttons(closed));
            Assert.Contains("No action is available", closed.Markup);
        }
    }

    [Fact]
    public void A_paid_cancel_names_the_money_and_the_dialog_can_be_dismissed_without_a_call()
    {
        var page = Open(FakeBookingAdmin.Detail());

        page.FindAll(".panel .row-actions button").Single(b => b.TextContent.Contains("Cancel and refund")).Click();

        var dialog = page.Find("dialog").TextContent;
        Assert.Contains("Cancel booking HB-001042 and refund 397.65 USD? This can't be undone.", dialog);
        Assert.Contains("goes back to the guest's card", dialog);
        page.Find(".dialog-actions .btn-secondary").Click();
        Assert.Empty(Bookings.Calls);
        Assert.Empty(page.FindAll("dialog h2"));
    }

    [Fact]
    public void An_unpaid_cancel_says_that_no_money_goes_back()
    {
        var page = Open(FakeBookingAdmin.Detail(paid: false));

        page.FindAll(".panel .row-actions button").Single(b => b.TextContent.Contains("Cancel booking")).Click();

        Assert.Contains("no money goes back", page.Find("dialog").TextContent);
        Assert.DoesNotContain("refund 397.65", page.Find("dialog").TextContent);
    }

    [Fact]
    public void Confirming_a_cancel_sends_the_version_shows_the_result_and_moves_focus_to_the_heading()
    {
        var page = Open(FakeBookingAdmin.Detail());
        Bookings.AfterAction = (_, d) => FakeBookingAdmin.Detail(status: BookingStatus.Cancelled, refund: RefundState.Pending, version: "v2");

        page.FindAll(".panel .row-actions button").Single(b => b.TextContent.Contains("Cancel and refund")).Click();
        page.Find(".dialog-actions .btn-danger").Click();

        Assert.Equal(["cancel 1042 v1"], Bookings.Calls);
        Assert.Contains("Booking cancelled. Refund requested.", page.Markup);
        Assert.Contains("Refund pending", page.Find(".page-header").TextContent);
        Assert.Equal("", Buttons(page));
        Assert.Contains("booking-title", Focused);
    }

    [Fact]
    public void Check_in_and_check_out_name_the_guest_and_report_success()
    {
        var page = Open(FakeBookingAdmin.Detail(checkIn: FakeBookingAdmin.Yes));
        Bookings.AfterAction = (_, _) => FakeBookingAdmin.Detail(status: BookingStatus.CheckedIn, checkOut: FakeBookingAdmin.Yes, version: "v2");

        page.FindAll(".panel .row-actions button").Single(b => b.TextContent == "Check in").Click();
        Assert.Contains("Check in J Bloggs to Sea 2?", page.Find("dialog").TextContent);
        page.Find(".dialog-actions .btn-primary").Click();
        Assert.Contains("Checked in.", page.Markup);

        Bookings.AfterAction = (_, _) => FakeBookingAdmin.Detail(status: BookingStatus.CheckedOut, version: "v3");
        page.FindAll(".panel .row-actions button").Single(b => b.TextContent == "Check out").Click();
        Assert.Contains("Check out J Bloggs?", page.Find("dialog").TextContent);
        page.Find(".dialog-actions .btn-primary").Click();
        Assert.Contains("Checked out.", page.Markup);
        Assert.Equal(["check-in 1042 v1", "check-out 1042 v2"], Bookings.Calls);
    }

    [Fact]
    public void A_retry_names_the_amount_and_shows_the_reason_of_the_failure_beforehand()
    {
        var page = Open(FakeBookingAdmin.Detail(status: BookingStatus.Cancelled, refund: RefundState.Failed, retry: FakeBookingAdmin.Yes));
        Assert.Contains("Card closed", page.Markup);
        Bookings.AfterAction = (_, _) => FakeBookingAdmin.Detail(status: BookingStatus.Cancelled, refund: RefundState.Pending, version: "v2");

        page.FindAll(".panel .row-actions button").Single(b => b.TextContent == "Retry refund").Click();
        Assert.Contains("Retry the 397.65 USD refund?", page.Find("dialog").TextContent);
        page.Find(".dialog-actions .btn-primary").Click();

        Assert.Equal(["retry 1042 v1"], Bookings.Calls);
        Assert.Contains("Refund retry started.", page.Markup);
    }

    [Fact]
    public void When_someone_else_acted_first_the_page_says_what_it_is_now_and_shows_the_latest_version()
    {
        var page = Open(FakeBookingAdmin.Detail(checkIn: FakeBookingAdmin.Yes));
        Bookings.ActionFailure = new AppException(ErrorCodes.StatusChanged, "changed") { CurrentStatus = BookingStatus.Cancelled };
        Bookings.Details[1042] = FakeBookingAdmin.Detail(status: BookingStatus.Cancelled, refund: RefundState.Pending, version: "v2");

        page.FindAll(".panel .row-actions button").Single(b => b.TextContent == "Check in").Click();
        page.Find(".dialog-actions .btn-primary").Click();

        Assert.Contains("This booking changed. It's now Cancelled.", page.Markup);
        Assert.Equal("", Buttons(page));
        Assert.Empty(page.FindAll("dialog h2"));
        Assert.Contains("booking-title", Focused);
    }

    [Fact]
    public void A_refusal_stays_in_the_dialog_with_the_service_text_and_other_failures_show_a_reference_only()
    {
        var page = Open(FakeBookingAdmin.Detail(checkIn: FakeBookingAdmin.Yes));
        Bookings.ActionFailure = new AppException(ErrorCodes.NotAllowed, "Check-in opens on 12 Jan 2027.");

        page.FindAll(".panel .row-actions button").Single(b => b.TextContent == "Check in").Click();
        page.Find(".dialog-actions .btn-primary").Click();
        Assert.Contains("Check-in opens on 12 Jan 2027.", page.Find("dialog").TextContent);

        Bookings.ActionFailure = new InvalidOperationException("secret detail");
        page.Find(".dialog-actions .btn-primary").Click();
        Assert.Contains("Reference:", page.Find("dialog").TextContent);
        Assert.DoesNotContain("secret detail", page.Markup);
    }

    [Fact]
    public void A_missing_booking_shows_not_found_with_a_way_back()
    {
        var page = Render<BookingView>(p => p.Add(x => x.Id, 999));

        Assert.Contains("This booking does not exist.", page.Markup);
        Assert.Contains("Back to bookings", page.Markup);
    }

    [Fact]
    public void A_failed_load_shows_a_reference_and_can_be_tried_again()
    {
        Bookings.Failure = new InvalidOperationException("secret detail");
        Bookings.Details[1042] = FakeBookingAdmin.Detail();

        var page = Render<BookingView>(p => p.Add(x => x.Id, 1042));

        Assert.Contains("Reference:", page.Markup);
        Assert.DoesNotContain("secret detail", page.Markup);
        Bookings.Failure = null;
        page.FindAll("button").Single(b => b.TextContent.Contains("Try again")).Click();
        Assert.Contains("Booking HB-001042", page.Find("h1").TextContent);
    }

    [Fact]
    public void A_negative_old_booking_is_shown_as_it_is_and_marked_for_review()
    {
        var row = FakeBookingAdmin.Row(9, needsReview: true, note: "Negative total") with { Total = -40m, Subtotal = -40m, Tax = 0m, CheckIn = new DateOnly(2027, 1, 15), CheckOut = new DateOnly(2027, 1, 12) };

        var page = Open(FakeBookingAdmin.Detail(9) with { Booking = row });

        Assert.Contains("-40.00 USD", page.Markup);
        Assert.Contains("dates invalid", page.Markup);
        Assert.Contains("Negative total", page.Markup);
    }
}
