using System.Net;
using Bunit;
using Common.Contracts.Bookings;
using HotelManagementSystem.BlazorWasm.Auth;
using HotelManagementSystem.BlazorWasm.Service;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using BookingPage = HotelManagementSystem.BlazorWasm.Pages.Bookings.BookingStatusPage;

namespace HotelManagementSystem.UnitTests.Guest;

/// <summary>G4: /booking/{id}, the page Stripe sends the guest back to. It shows only what the server says.</summary>
public class GuestBookingPageTests : GuestContext
{
    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private static BookingResult Booking(BookingStatus status = BookingStatus.Pending, RefundState refund = RefundState.None,
        bool paid = false, bool live = true, decimal total = 397.65m) =>
        new(7, "HB-000007", status, refund, paid, live ? new DateTime(2027, 1, 12, 10, 30, 0, DateTimeKind.Utc) : null,
            live ? "https://checkout.stripe.test/pay/cs_1" : null, 2, "Sea View 2", "Harbour Hotel",
            new DateOnly(2027, 1, 20), new DateOnly(2027, 1, 23), 2, 3, 120.50m, 361.50m, 10m, 36.15m, total, "USD");

    private static (HttpStatusCode, object?) Ok(BookingResult booking) => (HttpStatusCode.OK, booking);

    private async Task<IRenderedComponent<BookingPage>> OpenAsync(string query = "")
    {
        await SignInAsync();
        Navigation.NavigateTo("/booking/7" + query);
        return Render<BookingPage>(p => p.Add(x => x.Id, 7));
    }

    private static string Heading(IRenderedComponent<BookingPage> page) => page.Find("h1").TextContent;

    [Fact]
    public async Task Confirmed_ShowsTheBooking_WithTheServersAmounts_AndAsksStripeNothing()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking(BookingStatus.Confirmed, paid: true, live: false, total: 999.99m));

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal("Your room is booked", Heading(page)));
        Assert.Contains("Booking HB-000007", page.Markup);
        Assert.Contains("Sea View 2, Harbour Hotel", page.Markup);
        Assert.Contains("Wed 20 Jan 2027 to Sat 23 Jan 2027, 3 nights, 2 guests", page.Markup);
        Assert.Equal(["361.50 USD", "36.15 USD", "999.99 USD"], page.FindAll(".folio dd").Select(d => d.TextContent));
        Assert.Equal("bookings", page.Find(".page-actions a").GetAttribute("href"));
        Assert.Equal(0, Api.CallCount("POST /api/bookings/7/check-payment"));
    }

    [Fact]
    public async Task Waiting_ChecksThePayment_ThenShowsConfirmed_AndFocusesTheHeading()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking());
        Api.OnSequence("POST /api/bookings/7/check-payment", Ok(Booking()), Ok(Booking(BookingStatus.Confirmed, paid: true, live: false)));

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal("Your room is booked", Heading(page)));
        Assert.Equal(2, Api.CallCount("POST /api/bookings/7/check-payment"));
        // Focus follows every change of state: first "Checking", then the result.
        Assert.True(JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Count() >= 2);
        JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Last().Arguments[0].ShouldBeElementReferenceTo(page.Find("h1"));
        Assert.Equal("status", page.Find("h1").ParentElement!.GetAttribute("role"));
    }

    [Fact]
    public async Task Waiting_ShowsCheckingAtFirst_WithoutClaimingSuccess()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking());
        var gate = Api.Hold("POST /api/bookings/7/check-payment");
        Api.On("POST /api/bookings/7/check-payment", HttpStatusCode.OK, Booking(BookingStatus.Confirmed, paid: true, live: false));

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal("Checking your payment", Heading(page)));
        Assert.Contains("This usually takes a few seconds.", page.Markup);
        Assert.DoesNotContain("is booked", page.Markup);
        Assert.Equal("true", page.Find(".loading-state [aria-busy]").GetAttribute("aria-busy"));
        gate.SetResult();
        page.WaitForAssertion(() => Assert.Equal("Your room is booked", Heading(page)));
    }

    [Fact]
    public async Task StillWaiting_AfterTheWindow_StopsPolling_AndOffersWhatToDo()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking());
        Api.On("POST /api/bookings/7/check-payment", HttpStatusCode.OK, Booking());

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal("We haven't received your payment yet", Heading(page)));
        Assert.Contains("If you paid, you don't need to pay again. Your room is held until Tue 12 Jan 2027, 10:30 (UTC+00:00).", page.Markup);
        Assert.Equal(new BookingPolling(TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(15)).Attempts,
            Api.CallCount("POST /api/bookings/7/check-payment"));
        var actions = page.FindAll(".page-actions .btn").Select(b => b.TextContent.Trim()).ToList();
        Assert.Equal(["Check again", "Go to the payment page", "Release this room", "View my bookings"], actions);
        Assert.Equal("https://checkout.stripe.test/pay/cs_1", page.Find(".page-actions a").GetAttribute("href"));

        // Stopped: no more checks while the page just sits there.
        var count = Api.CallCount("POST /api/bookings/7/check-payment");
        await Task.Delay(60, Xunit.TestContext.Current.CancellationToken);
        Assert.Equal(count, Api.CallCount("POST /api/bookings/7/check-payment"));
    }

    [Fact]
    public async Task CheckAgain_AsksAgain_AndShowsTheNewState()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking());
        Api.On("POST /api/bookings/7/check-payment", HttpStatusCode.OK, Booking());
        var page = await OpenAsync();
        page.WaitForAssertion(() => Assert.Equal("We haven't received your payment yet", Heading(page)));
        Api.On("POST /api/bookings/7/check-payment", HttpStatusCode.OK, Booking(BookingStatus.Confirmed, paid: true, live: false));

        page.FindAll(".page-actions button").First(b => b.TextContent.Trim() == "Check again").Click();

        page.WaitForAssertion(() => Assert.Equal("Your room is booked", Heading(page)));
    }

    [Fact]
    public async Task NotCompleted_SaysNothingWasCharged_AndLinksBackToTheRoomWithTheStay()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking(BookingStatus.Expired, live: false));

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal("Payment not completed", Heading(page)));
        Assert.Contains("You haven't been charged, and the room is no longer held.", page.Markup);
        Assert.Equal("rooms/2?checkIn=2027-01-20&checkOut=2027-01-23&guests=2", page.Find(".page-actions a").GetAttribute("href"));
        Assert.Equal("Back to room", page.Find(".page-actions a").TextContent);
        Assert.Empty(page.FindAll(".folio"));
    }

    [Fact]
    public async Task ReturningFromTheCancelledPaymentPage_ReleasesTheHold_AndSaysSo()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking());
        Api.On("POST /api/bookings/7/abandon", HttpStatusCode.OK, Booking(BookingStatus.Expired, live: false));

        var page = await OpenAsync("?cancelled=true");

        page.WaitForAssertion(() => Assert.Equal("Payment not completed", Heading(page)));
        Assert.Equal(1, Api.CallCount("POST /api/bookings/7/abandon"));
        Assert.Equal(0, Api.CallCount("POST /api/bookings/7/check-payment"));
    }

    [Fact]
    public async Task ReloadingTheCancelledAddress_DoesNotAbandonAgain()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking(BookingStatus.Expired, live: false));

        var page = await OpenAsync("?cancelled=true");

        page.WaitForAssertion(() => Assert.Equal("Payment not completed", Heading(page)));
        Assert.Equal(0, Api.CallCount("POST /api/bookings/7/abandon"));
    }

    [Fact]
    public async Task CancelledAddress_ForABookingPaidMeanwhile_NeverAbandonsItAndShowsItConfirmed()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking(BookingStatus.Confirmed, paid: true, live: false));

        var page = await OpenAsync("?cancelled=true");

        page.WaitForAssertion(() => Assert.Equal("Your room is booked", Heading(page)));
        Assert.Equal(0, Api.CallCount("POST /api/bookings/7/abandon"));
    }

    [Theory]
    [InlineData(RefundState.Pending, "We're refunding 397.65 USD to your card.")]
    [InlineData(RefundState.Refunded, "We've refunded 397.65 USD. Your bank may take a few days to show it.")]
    [InlineData(RefundState.Failed, "The refund is delayed. The hotel can see this and will retry.")]
    public async Task PaidTooLate_SaysTheRoomWasTaken_AndWhereTheRefundIs(RefundState refund, string text)
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking(BookingStatus.Expired, refund, paid: true, live: false));

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal("The room was taken before your payment arrived", Heading(page)));
        Assert.Contains(text, page.Find("[role=status]").TextContent);
        Assert.DoesNotContain("haven't been charged", page.Markup);
        Assert.DoesNotContain("is booked", page.Markup);
        Assert.Equal("bookings", page.Find(".page-actions a").GetAttribute("href"));
    }

    [Fact]
    public async Task ExpiredWithMoneyReceivedButNoRefundYet_IsStillALatePayment_NotAFreeExpiry()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking(BookingStatus.Expired, RefundState.None, paid: true, live: false));

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal("The room was taken before your payment arrived", Heading(page)));
        Assert.DoesNotContain("haven't been charged", page.Markup);
    }

    [Fact]
    public async Task Cancelled_ShowsTheRefund()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking(BookingStatus.Cancelled, RefundState.Pending, paid: true, live: false));

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal("This booking was cancelled", Heading(page)));
        Assert.Contains("Your refund of 397.65 USD is in progress.", page.Markup);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task NotFoundOrNotMine_SaysSo_WithoutDetails(HttpStatusCode status)
    {
        Api.On("GET /api/bookings/7", status, new { code = "not_found", detail = "Booking 7 belongs to someone else" });

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal("Booking not found", Heading(page)));
        Assert.DoesNotContain("someone else", page.Markup);
        Assert.Empty(page.FindAll("[role=alert]"));
        Assert.Equal("bookings", page.Find(".page-actions a").GetAttribute("href"));
    }

    [Fact]
    public async Task WhenStripeCannotBeAsked_SaysDontPayAgain_AndChecksAgainOnRequest()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking());
        Api.On("POST /api/bookings/7/check-payment", HttpStatusCode.ServiceUnavailable,
            new { code = "payment_unavailable", detail = "Payment is not available right now.", referenceId = "ref-5" });

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal("We can't check your payment right now", Heading(page)));
        Assert.Contains("Don't pay again.", page.Markup);
        Assert.Contains("ref-5", page.Markup);
        Assert.DoesNotContain("is booked", page.Markup);
        Assert.Equal(1, Api.CallCount("POST /api/bookings/7/check-payment"));

        Api.On("POST /api/bookings/7/check-payment", HttpStatusCode.OK, Booking(BookingStatus.Confirmed, paid: true, live: false));
        page.Find(".page-actions button").Click();

        page.WaitForAssertion(() => Assert.Equal("Your room is booked", Heading(page)));
    }

    [Fact]
    public async Task WhenTheBookingCannotBeRead_ShowsAnErrorWithReference_NeverSuccess_AndRetries()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.InternalServerError, new { referenceId = "ref-8", detail = "SqlException" });

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal("We couldn't check your booking", Heading(page)));
        Assert.Contains("Don't pay again.", page.Markup);
        Assert.Contains("ref-8", page.Find("[role=alert]").TextContent);
        Assert.DoesNotContain("SqlException", page.Markup);
        Assert.DoesNotContain("is booked", page.Markup);

        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking(BookingStatus.Confirmed, paid: true, live: false));
        page.Find(".banner-action button").Click();

        page.WaitForAssertion(() => Assert.Equal("Your room is booked", Heading(page)));
    }

    [Fact]
    public async Task WhenTheNetworkIsDown_ShowsTheSameError()
    {
        Api.Fail("GET /api/bookings/7");

        var page = await OpenAsync();

        page.WaitForAssertion(() => Assert.Equal("We couldn't check your booking", Heading(page)));
        Assert.Contains(ApiClient.UnreachableText, page.Find("[role=alert]").TextContent);
    }

    [Fact]
    public async Task ExpiredSession_RemovesThePage_AndMarksTheSessionEnded()
    {
        var account = await SignInAsync();
        Api.On("GET /api/bookings/7", HttpStatusCode.Unauthorized, "");
        Navigation.NavigateTo("/booking/7");

        var page = Render<BookingPage>(p => p.Add(x => x.Id, 7));

        page.WaitForAssertion(() => Assert.True(account.SessionEnded));
        Assert.DoesNotContain("is booked", page.Markup);
    }

    [Fact]
    public async Task Reload_AndASecondTab_ShowTheSameStateFromTheServer()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking(BookingStatus.Confirmed, paid: true, live: false));
        var first = await OpenAsync();
        var second = Render<BookingPage>(p => p.Add(x => x.Id, 7));

        first.WaitForAssertion(() => Assert.Equal("Your room is booked", Heading(first)));
        second.WaitForAssertion(() => Assert.Equal("Your room is booked", Heading(second)));
        // Nothing was kept in the browser: there is no local storage entry to go stale.
        Assert.Equal(0, await Storage.LengthAsync(Xunit.TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Release_AsksToConfirm_ThenAbandonsOnce_EvenOnADoubleClick()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking());
        Api.On("POST /api/bookings/7/check-payment", HttpStatusCode.OK, Booking());
        var page = await OpenAsync();
        page.WaitForAssertion(() => Assert.Equal("We haven't received your payment yet", Heading(page)));
        var gate = Api.Hold("POST /api/bookings/7/abandon");
        Api.On("POST /api/bookings/7/abandon", HttpStatusCode.OK, Booking(BookingStatus.Expired, live: false));

        page.FindAll(".page-actions button").First(b => b.TextContent.Trim() == "Release this room").Click();
        page.WaitForElement("dialog h2");
        var dialog = page.Find("dialog");
        Assert.Equal("Release this room?", dialog.QuerySelector("h2")!.TextContent);
        Assert.True(dialog.QuerySelector("button[autofocus]")!.TextContent == "Keep holding");
        Assert.Equal(0, Api.CallCount("POST /api/bookings/7/abandon"));

        var confirm = dialog.QuerySelectorAll(".dialog-actions button").Last();
        Assert.Equal("Release the room", confirm.TextContent.Trim());
        confirm.Click();
        page.Find("dialog .dialog-actions button:last-child").Click();
        gate.SetResult();

        page.WaitForAssertion(() => Assert.Equal("Payment not completed", Heading(page)));
        Assert.Equal(1, Api.CallCount("POST /api/bookings/7/abandon"));
    }

    [Fact]
    public async Task Release_Failing_ShowsTheErrorInTheDialog_AndKeepsTheHold()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking());
        Api.On("POST /api/bookings/7/check-payment", HttpStatusCode.OK, Booking());
        var page = await OpenAsync();
        page.WaitForAssertion(() => Assert.Equal("We haven't received your payment yet", Heading(page)));
        Api.Fail("POST /api/bookings/7/abandon");
        page.FindAll(".page-actions button").First(b => b.TextContent.Trim() == "Release this room").Click();

        page.WaitForElement("dialog .dialog-actions button:last-child").Click();

        page.WaitForAssertion(() => Assert.Contains(ApiClient.UnreachableText, page.Find("dialog .banner").TextContent));
        Assert.Equal("We haven't received your payment yet", Heading(page));
        page.Find("dialog .dialog-actions button:first-child").Click();
        Assert.Empty(page.FindAll("dialog h2"));
    }

    [Fact]
    public async Task LeavingThePage_StopsTheChecks()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking());
        Api.On("POST /api/bookings/7/check-payment", HttpStatusCode.OK, Booking());
        var page = await OpenAsync();
        page.WaitForAssertion(() => Assert.True(Api.CallCount("POST /api/bookings/7/check-payment") >= 1));

        await page.InvokeAsync(() => page.Instance.Dispose());
        var count = Api.CallCount("POST /api/bookings/7/check-payment");
        await Task.Delay(60, Xunit.TestContext.Current.CancellationToken);

        Assert.True(Api.CallCount("POST /api/bookings/7/check-payment") <= count + 1);
    }
}
