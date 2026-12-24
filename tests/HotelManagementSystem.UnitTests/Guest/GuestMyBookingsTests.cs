using System.Net;
using Bunit;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorWasm.Service;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MyBookingsPage = HotelManagementSystem.BlazorWasm.Pages.Bookings.MyBookings;

namespace HotelManagementSystem.UnitTests.Guest;

/// <summary>G5: /bookings.</summary>
public class GuestMyBookingsTests : GuestContext
{
    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private static MyBooking Row(int id = 7, BookingStatus status = BookingStatus.Confirmed, RefundState refund = RefundState.None,
        bool canCancel = true, string? blocked = null, bool hold = false, int? guests = 2, decimal? rate = 120.50m,
        string? image = "http://img.test/a.jpg", decimal total = 397.65m) =>
        new(id, $"HB-{id:000000}", 2, "Sea View 2", "Harbour Hotel", image, new DateOnly(2027, 1, 20), new DateOnly(2027, 1, 23),
            guests, 3, rate, 361.50m, 10m, 36.15m, total, "USD", status, refund, status == BookingStatus.Confirmed,
            hold ? new DateTime(2027, 1, 12, 10, 30, 0, DateTimeKind.Utc) : null, canCancel, new DateOnly(2027, 1, 18), blocked,
            false, null, null, new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc));

    private static PagedResult<MyBooking> Page(int total, int page = 1, params MyBooking[] rows) => new(rows, page, 20, total);

    private async Task<IRenderedComponent<MyBookingsPage>> OpenAsync(string query = "")
    {
        await SignInAsync();
        Navigation.NavigateTo("/bookings" + query);
        return Render<MyBookingsPage>();
    }

    private static string Cancel => ".booking-row .room-price button";

    [Fact]
    public async Task List_ShowsEachBookingWithTheServersDatesAndAmounts()
    {
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(1, 1, Row(total: 999.99m)));

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal("Sea View 2, Harbour Hotel", page.Find(".booking-row h2").TextContent));
        Assert.Equal("/api/bookings?page=1", Api.Addresses.Last());
        Assert.Contains("Wed 20 Jan 2027 to Sat 23 Jan 2027, 2 guests", page.Find(".booking-row").TextContent);
        Assert.Contains("Booking HB-000007", page.Find(".booking-row").TextContent);
        Assert.Equal("Confirmed", page.Find(".booking-row .badge").TextContent);
        Assert.Equal(["361.50 USD", "36.15 USD", "999.99 USD"], page.FindAll(".folio dd").Select(d => d.TextContent));
        Assert.Contains("Cancel free until Mon 18 Jan 2027", page.Find(".room-price").TextContent);
        Assert.Contains("Cancel booking: Sea View 2, Wed 20 Jan 2027", page.Find(Cancel).TextContent);
        Assert.Equal("My bookings", page.Find("h1").TextContent);
    }

    [Theory]
    [InlineData(BookingStatus.Pending, "Awaiting payment")]
    [InlineData(BookingStatus.Confirmed, "Confirmed")]
    [InlineData(BookingStatus.CheckedIn, "Checked in")]
    [InlineData(BookingStatus.CheckedOut, "Completed")]
    [InlineData(BookingStatus.Cancelled, "Cancelled")]
    [InlineData(BookingStatus.Expired, "Not completed")]
    public async Task EveryStatus_HasItsWord(BookingStatus status, string label)
    {
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(1, 1, Row(status: status, canCancel: false, hold: status == BookingStatus.Pending)));

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal(label, page.Find(".booking-row .badge").TextContent));
    }

    [Theory]
    [InlineData(RefundState.Pending, "Refund in progress")]
    [InlineData(RefundState.Refunded, "Refunded")]
    [InlineData(RefundState.Failed, "Refund delayed")]
    public async Task EveryRefundState_IsASecondBadge(RefundState state, string label)
    {
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(1, 1, Row(status: BookingStatus.Cancelled, refund: state, canCancel: false)));

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal(["Cancelled", label], page.FindAll(".booking-row .badge").Select(b => b.TextContent)));
    }

    [Fact]
    public async Task NoRefund_ShowsNoSecondBadge()
    {
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(1, 1, Row()));

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Single(page.FindAll(".booking-row .badge")));
        Assert.Empty(page.FindAll(".booking-row .room-text button"));
    }

    [Fact]
    public async Task ARefundInProgress_CanBeRefreshed_UntilItIsDone()
    {
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(1, 1, Row(status: BookingStatus.Cancelled, refund: RefundState.Pending, canCancel: false)));
        var page = await OpenAsync();
        page.WaitForElement(".booking-row");
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(1, 1, Row(status: BookingStatus.Cancelled, refund: RefundState.Refunded, canCancel: false)));

        page.Find(".booking-row .room-text button").Click();

        page.WaitForAssertion(() =>
        {
            Assert.Equal(["Cancelled", "Refunded"], page.FindAll(".booking-row .badge").Select(b => b.TextContent));
            Assert.Empty(page.FindAll(".booking-row .room-text button"));
        });
    }

    [Fact]
    public async Task ConfirmedBookingPastTheWindow_ShowsTheReasonAndNoCancelButton()
    {
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(2, 1,
            Row(7, canCancel: false), Row(8, canCancel: false, blocked: "Check-in is tomorrow.")));

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".booking-row").Count));
        Assert.Empty(page.FindAll(Cancel));
        var rows = page.FindAll(".booking-row .room-price");
        Assert.Contains("Online cancellation closed on Mon 18 Jan 2027. Contact the hotel.", rows[0].TextContent);
        Assert.Contains("Check-in is tomorrow.", rows[1].TextContent);
    }

    [Fact]
    public async Task AwaitingPayment_ShowsTheHold_AndLinksBackToTheRoomWithTheStay()
    {
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(1, 1, Row(status: BookingStatus.Pending, canCancel: false, hold: true)));

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Contains("Held until Tue 12 Jan 2027, 10:30 (UTC+00:00)", page.Find(".room-price").TextContent));
        Assert.Equal("rooms/2?checkIn=2027-01-20&checkOut=2027-01-23&guests=2", page.Find(".room-price a").GetAttribute("href"));
        Assert.Contains("Resume payment", page.Find(".room-price a").TextContent);
        Assert.Empty(page.FindAll(Cancel));
    }

    [Fact]
    public async Task MigratedBooking_WithoutGuestsRateOrImage_StillShows()
    {
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(1, 1, Row(guests: null, rate: null, image: null)));

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".booking-row")));
        Assert.DoesNotContain("guest", page.Find(".room-facts").TextContent);
        Assert.Equal("3 nights", page.Find(".folio dt").TextContent);
        Assert.Equal("No photo of Sea View 2 yet", page.Find(".booking-row [role=img]").GetAttribute("aria-label"));
    }

    [Fact]
    public async Task Empty_SaysSoAndOffersARoom()
    {
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(0));

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal("You have no bookings yet.", page.Find(".empty-state h2").TextContent));
        Assert.Equal("rooms", page.Find(".empty-state a").GetAttribute("href"));
    }

    [Fact]
    public async Task APagePastTheEnd_OffersTheFirstPage()
    {
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(3, 9));

        var page = await OpenAsync("?page=9");

        page.WaitForAssertion(() => Assert.Contains("no bookings on this page", page.Find(".empty-state").TextContent));
        Assert.Equal("/api/bookings?page=9", Api.Addresses.Last());
    }

    [Fact]
    public async Task Loading_ShowsASkeleton_ThenTheRows()
    {
        var gate = Api.Hold("GET /api/bookings");
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(1, 1, Row()));

        var page = await OpenAsync();

        Assert.Equal("Loading your bookings", page.Find(".loading-state .visually-hidden").TextContent);
        Assert.Equal("true", page.Find("[aria-busy]").GetAttribute("aria-busy"));
        gate.SetResult();
        page.WaitForElement(".booking-row");
    }

    [Fact]
    public async Task Error_ShowsTheReference_NoExceptionText_AndRetries()
    {
        Api.On("GET /api/bookings", HttpStatusCode.InternalServerError, new { referenceId = "ref-2", detail = "SqlException" });
        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Contains("ref-2", page.Find("[role=alert]").TextContent));
        Assert.DoesNotContain("SqlException", page.Markup);

        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(1, 1, Row()));
        page.Find(".banner-action button").Click();

        page.WaitForElement(".booking-row");
    }

    [Fact]
    public async Task ExpiredSession_RemovesTheList()
    {
        var account = await SignInAsync();
        Api.On("GET /api/bookings", HttpStatusCode.Unauthorized, "");
        Navigation.NavigateTo("/bookings");

        var page = Render<MyBookingsPage>();

        page.WaitForAssertion(() => Assert.True(account.SessionEnded));
        Assert.Empty(page.FindAll(".booking-row"));
        Assert.Empty(page.FindAll("[role=alert]"));
    }

    [Fact]
    public async Task Paging_GoesThroughTheAddress_AndLoadsThatPage()
    {
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(45, 1, Row()));
        var page = await OpenAsync();
        page.WaitForElement(".pagination");
        Assert.Equal("Page 1 of 3", page.Find(".pagination-position").TextContent);

        page.FindAll(".pagination button")[1].Click();

        Assert.EndsWith("bookings?page=2", Navigation.Uri);
        page.WaitForAssertion(() => Assert.Equal("/api/bookings?page=2", Api.Addresses.Last()));
    }

    [Fact]
    public async Task Cancel_AsksFirst_NamingTheRefund_AndKeepingTheBookingChangesNothing()
    {
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(1, 1, Row()));
        var page = await OpenAsync();
        page.WaitForElement(Cancel);

        page.Find(Cancel).Click();

        var dialog = page.Find("dialog");
        Assert.Equal("Cancel this booking?", dialog.QuerySelector("h2")!.TextContent);
        Assert.Contains("Sea View 2, Wed 20 Jan 2027 to Sat 23 Jan 2027. We'll refund 397.65 USD to your card.", dialog.TextContent);
        var buttons = dialog.QuerySelectorAll(".dialog-actions button");
        Assert.Equal(["Keep booking", "Cancel booking"], buttons.Select(b => b.TextContent.Trim()));
        Assert.NotNull(buttons[0].GetAttribute("autofocus"));

        buttons[0].Click();

        Assert.Empty(page.FindAll("dialog h2"));
        Assert.Equal(0, Api.CallCount("POST /api/bookings/7/cancel"));
        Assert.Equal("Confirmed", page.Find(".booking-row .badge").TextContent);
    }

    [Fact]
    public async Task Cancel_Confirmed_UpdatesTheRow_SaysSo_AndFocusesTheHeading_EvenOnADoubleClick()
    {
        var hms = JSInterop.SetupModule("./_content/HotelManagementSystem.Components/js/hms.js");
        hms.Mode = JSRuntimeMode.Loose;
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(1, 1, Row()));
        var page = await OpenAsync();
        page.WaitForElement(Cancel);
        var gate = Api.Hold("POST /api/bookings/7/cancel");
        Api.On("POST /api/bookings/7/cancel", HttpStatusCode.OK, Row(status: BookingStatus.Cancelled, refund: RefundState.Pending, canCancel: false));
        page.Find(Cancel).Click();

        page.Find("dialog .dialog-actions button:last-child").Click();
        var busy = page.Find("dialog .dialog-actions button:last-child");
        Assert.Equal("Cancelling...", busy.TextContent.Trim());
        Assert.True(busy.HasAttribute("disabled"));
        busy.Click();
        gate.SetResult();

        page.WaitForAssertion(() => Assert.Equal(["Cancelled", "Refund in progress"], page.FindAll(".booking-row .badge").Select(b => b.TextContent)));
        Assert.Equal(1, Api.CallCount("POST /api/bookings/7/cancel"));
        Assert.Equal(1, Api.CallCount("GET /api/bookings"));
        Assert.Contains("Booking cancelled. Your refund is in progress.", page.Find(".banner-success").TextContent);
        Assert.Empty(page.FindAll("dialog h2"));
        Assert.Equal("booking-7", page.Find(".booking-row h2").Id);
        page.WaitForAssertion(() => Assert.Equal("booking-7", hms.Invocations["focusById"].Last().Arguments[0]));
        Assert.Empty(page.FindAll(Cancel));
    }

    [Theory]
    [InlineData("not_allowed", "Online cancellation closed for this booking.", "Online cancellation closed for this booking.")]
    [InlineData("status_changed", "x", "This booking changed while you were looking. It's now checked in.")]
    public async Task Cancel_Refused_ReloadsTheRow_AndSaysWhy(string code, string detail, string shown)
    {
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(1, 1, Row()));
        var page = await OpenAsync();
        page.WaitForElement(Cancel);
        Api.On("POST /api/bookings/7/cancel", HttpStatusCode.Conflict, new { code, detail, currentStatus = "checkedIn" });
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(1, 1, Row(status: BookingStatus.CheckedIn, canCancel: false)));
        page.Find(Cancel).Click();

        page.Find("dialog .dialog-actions button:last-child").Click();

        page.WaitForAssertion(() =>
        {
            Assert.Equal("Checked in", page.Find(".booking-row .badge").TextContent);
            Assert.Contains(shown, page.Find(".banner-warning").TextContent);
        });
        Assert.Empty(page.FindAll("dialog h2"));
        Assert.Equal(2, Api.CallCount("GET /api/bookings"));
    }

    [Fact]
    public async Task Cancel_FailingOtherwise_KeepsTheDialogOpen_WithTheError_AndCanBeTriedAgain()
    {
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(1, 1, Row()));
        var page = await OpenAsync();
        page.WaitForElement(Cancel);
        Api.Fail("POST /api/bookings/7/cancel");
        page.Find(Cancel).Click();

        page.Find("dialog .dialog-actions button:last-child").Click();

        page.WaitForAssertion(() => Assert.Contains(ApiClient.UnreachableText, page.Find("dialog .banner").TextContent));
        Assert.False(page.Find("dialog .dialog-actions button:last-child").HasAttribute("disabled"));
        Assert.Equal("Confirmed", page.Find(".booking-row .badge").TextContent);

        Api.On("POST /api/bookings/7/cancel", HttpStatusCode.OK, Row(status: BookingStatus.Cancelled, refund: RefundState.Pending, canCancel: false));
        page.Find("dialog .dialog-actions button:last-child").Click();

        page.WaitForAssertion(() => Assert.Equal("Cancelled", page.Find(".booking-row .badge").TextContent));
    }

    [Fact]
    public async Task Keyboard_RowsAreAListWithHeadings_AndActionsNameTheirBooking()
    {
        Api.On("GET /api/bookings", HttpStatusCode.OK, Page(2, 1, Row(7), Row(8)));
        var page = await OpenAsync();
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("ul.booking-list > li").Count));

        Assert.Equal(["H2", "H2"], page.FindAll(".booking-row h2").Select(h => h.TagName));
        Assert.All(page.FindAll(Cancel), b => Assert.Contains("Sea View 2", b.TextContent));
        Assert.Equal("-1", page.Find(".booking-row h2").GetAttribute("tabindex"));
    }
}
