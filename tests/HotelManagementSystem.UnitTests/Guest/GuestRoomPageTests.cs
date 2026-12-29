using System.Net;
using Bunit;
using Common.Contracts.Bookings;
using Common.Contracts.Rooms;
using HotelManagementSystem.BlazorWasm.Auth;
using HotelManagementSystem.BlazorWasm.Service;
using HotelManagementSystem.BlazorWasm.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using RoomPage = HotelManagementSystem.BlazorWasm.Pages.HotelRooms.RoomDetails;

namespace HotelManagementSystem.UnitTests.Guest;

/// <summary>G3: the room page, its price from the server, and the checkout that leaves for the payment page.</summary>
public class GuestRoomPageTests : GuestContext
{
    private const string Stay = "?checkIn=2027-01-20&checkOut=2027-01-23&guests=2";
    private const string FromHotelSearch = Stay + "&hotelId=1";

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private static RoomDetails Info(int occupancy = 2) =>
        new(2, "Sea View 2", 1, "Harbour Hotel", "4 Quay Road", new DateOnly(2027, 1, 12), "Double", ["Wifi", "Balcony"],
            "A room.", 320m, occupancy, 120.50m, ["http://img.test/a.jpg", "http://img.test/b.jpg"], null, 0);

    private static Quote QuoteOf(bool available = true, ActiveHold? hold = null, bool canCancel = true, int nights = 3,
        decimal total = 397.65m) =>
        new(2, new DateOnly(2027, 1, 20), new DateOnly(2027, 1, 20).AddDays(nights), 2, available, nights, 120.50m, 361.50m, 10m,
            36.15m, total, "USD", 2, new DateOnly(2027, 1, 18), canCancel, hold, new DateOnly(2027, 1, 12));

    private static readonly CheckoutResult Checkout = new(7, "HB-000007", "https://checkout.stripe.test/pay/cs_1",
        new DateTime(2027, 1, 12, 10, 30, 0, DateTimeKind.Utc), false);

    private async Task<IRenderedComponent<RoomPage>> OpenAsync(string query = Stay, Quote? quote = null)
    {
        await SignInAsync();
        Api.On("GET /api/rooms/2", HttpStatusCode.OK, Info());
        Api.On("GET /api/rooms/2/quote", HttpStatusCode.OK, quote ?? QuoteOf());
        Navigation.NavigateTo("/rooms/2" + query);
        var page = Render<RoomPage>(p => p.Add(x => x.Id, 2));
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".folio:not([aria-busy])")));
        return page;
    }

    private static string PayLabel(IRenderedComponent<RoomPage> page) => page.Find(".booking .btn-block").TextContent.Trim();

    [Fact]
    public async Task Room_ShowsTheBreakdownFromTheServer_AndAsksForTheStayInTheAddress()
    {
        var page = await OpenAsync();

        Assert.Equal("Sea View 2", page.Find("h1").TextContent);
        Assert.Equal(["3 nights x 120.50 USD", "Tax (10%)", "Total"], page.FindAll(".folio dt").Select(e => e.TextContent));
        Assert.Equal(["361.50 USD", "36.15 USD", "397.65 USD"], page.FindAll(".folio dd").Select(e => e.TextContent));
        Assert.Contains("Free cancellation until Mon 18 Jan 2027.", page.Find(".booking-note").TextContent);
        Assert.Contains("hold the room for 30 minutes", page.Find(".booking-note").TextContent);
        Assert.Contains("Ann Guest", page.Find(".booked-for").TextContent);
        Assert.Equal("Continue to payment", PayLabel(page));
        Assert.Equal("/api/rooms/2/quote?checkIn=2027-01-20&checkOut=2027-01-23&guests=2", Api.Addresses.Last(a => a.Contains("/quote")));
    }

    [Fact]
    public async Task Room_NeverComputesMoney_ItShowsWhateverTheServerSays()
    {
        var page = await OpenAsync(quote: QuoteOf(total: 999.99m));

        Assert.Equal("999.99 USD", page.Find(".folio-total dd").TextContent);
    }

    [Fact]
    public async Task Room_WithoutDates_StartsOnTheHotelsOwnToday_FromTheServer()
    {
        await OpenAsync(query: "");

        Assert.Equal("/api/rooms/2/quote?checkIn=2027-01-12&checkOut=2027-01-13&guests=1", Api.Addresses.Last(a => a.Contains("/quote")));
    }

    [Fact]
    public async Task Room_ChangingTheDates_HidesTheOldTotal_AsksAgain_AndKeepsTheAddress()
    {
        var page = await OpenAsync();
        var gate = Api.Hold("GET /api/rooms/2/quote");
        Api.On("GET /api/rooms/2/quote", HttpStatusCode.OK, QuoteOf(nights: 4, total: 530.20m));

        page.Find("#check-out").Change("2027-01-24");

        // While the server works the price is dashes, never the old total, and the pay button waits.
        Assert.Equal("Calculating price", page.Find(".folio .visually-hidden").TextContent);
        Assert.DoesNotContain("397.65", page.Find(".folio").TextContent);
        Assert.True(page.Find(".booking .btn-block").HasAttribute("disabled"));
        Assert.EndsWith("/rooms/2?checkIn=2027-01-20&checkOut=2027-01-24&guests=2", Navigation.Uri);

        gate.SetResult();
        page.WaitForAssertion(() => Assert.Equal("530.20 USD", page.Find(".folio-total dd").TextContent));
        Assert.False(page.Find(".booking .btn-block").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Room_CheckInAfterCheckOut_MovesCheckOutAndAsksOnce()
    {
        var page = await OpenAsync();
        var before = Api.CallCount("GET /api/rooms/2/quote");

        page.Find("#check-in").Change("2027-02-01");

        page.WaitForAssertion(() => Assert.Equal(before + 1, Api.CallCount("GET /api/rooms/2/quote")));
        Assert.Equal("2027-02-02", page.Find("#check-out").GetAttribute("value"));
        Assert.Contains("checkIn=2027-02-01&checkOut=2027-02-02", Navigation.Uri);
    }

    [Fact]
    public async Task Room_NoLongerFreeForTheDates_ExplainsAndDisablesThePayButton()
    {
        var page = await OpenAsync(quote: QuoteOf(available: false));

        Assert.Contains("Not free for these dates.", page.Find("#unavailable-note").TextContent);
        var button = page.Find(".booking .btn-block");
        Assert.True(button.HasAttribute("disabled"));
        Assert.Equal("unavailable-note", button.GetAttribute("aria-describedby"));
        Assert.Contains("Not available for these dates", page.Find(".folio").TextContent);
    }

    [Fact]
    public async Task Room_CannotBeCancelledOnline_SaysSo()
    {
        var page = await OpenAsync(quote: QuoteOf(canCancel: false));

        Assert.Contains("This booking can't be cancelled online.", page.Find(".booking-note").TextContent);
    }

    [Fact]
    public async Task Room_WithMyOwnLiveHold_OffersToResume()
    {
        var hold = new ActiveHold(7, new DateTime(2027, 1, 12, 10, 30, 0, DateTimeKind.Utc));
        var page = await OpenAsync(quote: QuoteOf(hold: hold));

        Assert.Equal("Resume payment", PayLabel(page));
        Assert.Contains("You're already holding this room until Tue 12 Jan 2027, 10:30 (UTC+00:00).", page.Find(".booking .banner").TextContent);
    }

    [Fact]
    public async Task Checkout_SendsOnlyRoomDatesAndGuests_AndLeavesForThePaymentPage()
    {
        var page = await OpenAsync();
        Api.On("POST /api/bookings", HttpStatusCode.Created, Checkout);

        page.Find(".booking .btn-block").Click();

        page.WaitForAssertion(() => Assert.Equal("https://checkout.stripe.test/pay/cs_1", Navigation.Uri));
        var body = Api.Calls.Single(c => c.Route == "POST /api/bookings").Body;
        Assert.Equal("""{"roomId":2,"checkIn":"2027-01-20","checkOut":"2027-01-23","guests":2}""", body);
    }

    [Fact]
    public async Task Checkout_DoubleClick_OpensOnePayment()
    {
        var page = await OpenAsync();
        var gate = Api.Hold("POST /api/bookings");
        Api.On("POST /api/bookings", HttpStatusCode.Created, Checkout);

        page.Find(".booking .btn-block").Click();
        var busy = page.Find(".booking .btn-block");
        Assert.Equal("Opening payment...", busy.TextContent.Trim());
        Assert.True(busy.HasAttribute("disabled"));
        Assert.Equal("true", busy.GetAttribute("aria-disabled"));
        busy.Click();
        gate.SetResult();

        page.WaitForAssertion(() => Assert.Equal("https://checkout.stripe.test/pay/cs_1", Navigation.Uri));
        Assert.Equal(1, Api.CallCount("POST /api/bookings"));
    }

    [Fact]
    public async Task Checkout_ResumedHold_GoesToTheSamePaymentPage()
    {
        var hold = new ActiveHold(7, new DateTime(2027, 1, 12, 10, 30, 0, DateTimeKind.Utc));
        var page = await OpenAsync(quote: QuoteOf(hold: hold));
        Api.On("POST /api/bookings", HttpStatusCode.OK, Checkout with { Resumed = true });

        page.Find(".booking .btn-block").Click();

        page.WaitForAssertion(() => Assert.Equal("https://checkout.stripe.test/pay/cs_1", Navigation.Uri));
    }

    [Fact]
    public async Task Checkout_WhenPaymentIsUnavailable_KeepsTheFormAndNothingIsHeld()
    {
        var page = await OpenAsync();
        Api.On("POST /api/bookings", HttpStatusCode.ServiceUnavailable, new
        {
            code = "payment_unavailable", detail = "Stripe down", referenceId = "ref-9"
        });

        page.Find(".booking .btn-block").Click();

        page.WaitForAssertion(() =>
        {
            var alert = page.Find("#checkout-error [role=alert]");
            Assert.Contains("Nothing was charged and no room is held.", alert.TextContent);
            Assert.Contains("ref-9", alert.TextContent);
            Assert.False(page.Find(".booking .btn-block").HasAttribute("disabled"));
        });
        Assert.Equal("2027-01-23", page.Find("#check-out").GetAttribute("value"));
        Assert.Equal("2", page.Find("#guests").GetAttribute("value"));
        Assert.DoesNotContain("Stripe down", page.Markup);
        Assert.EndsWith("/rooms/2" + Stay, Navigation.Uri);
    }

    [Fact]
    public async Task Checkout_WhenTheRoomWasTaken_SaysSo_RefreshesThePrice_AndLinksToResultsWithTheSameDates()
    {
        var page = await OpenAsync(FromHotelSearch);
        Api.On("POST /api/bookings", HttpStatusCode.Conflict, new { code = "room_unavailable", detail = "taken" });
        Api.On("GET /api/rooms/2/quote", HttpStatusCode.OK, QuoteOf(available: false));

        page.Find(".booking .btn-block").Click();

        page.WaitForAssertion(() =>
        {
            Assert.Contains("This room is no longer free for those dates.", page.Find("#checkout-error").TextContent);
            Assert.True(page.Find(".booking .btn-block").HasAttribute("disabled"));
        });
        Assert.Equal("rooms?hotelId=1&checkIn=2027-01-20&checkOut=2027-01-23&guests=2",
            page.Find("#checkout-error a").GetAttribute("href"));
    }

    [Fact]
    public async Task Checkout_WhenIAlreadyHoldAnotherStay_LinksToThatBooking()
    {
        var page = await OpenAsync();
        Api.On("POST /api/bookings", HttpStatusCode.Conflict, new { code = "own_hold_exists", bookingId = 5, detail = "x" });

        page.Find(".booking .btn-block").Click();

        page.WaitForAssertion(() =>
        {
            Assert.Contains("already holding this room for other dates", page.Find("#checkout-error").TextContent);
            Assert.Equal("booking/5", page.Find("#checkout-error a").GetAttribute("href"));
        });
    }

    [Fact]
    public async Task Checkout_ServerFieldErrors_AreShownByTheField()
    {
        var page = await OpenAsync();
        Api.On("POST /api/bookings", HttpStatusCode.BadRequest, new
        {
            code = "validation_failed", errors = new Dictionary<string, string[]> { ["guests"] = ["This room sleeps 2."] }
        });
        Api.On("GET /api/rooms/2/quote", HttpStatusCode.BadRequest, new
        {
            code = "validation_failed", errors = new Dictionary<string, string[]> { ["guests"] = ["This room sleeps 2."] }
        });

        page.Find(".booking .btn-block").Click();

        page.WaitForAssertion(() => Assert.Contains("This room sleeps 2.", page.Find("#guests-error").TextContent));
        Assert.Equal("true", page.Find("#guests").GetAttribute("aria-invalid"));
        Assert.True(page.Find(".booking .btn-block").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Checkout_AfterSignOutInAnotherTab_StartsNoPayment()
    {
        JSInterop.Setup<string?>("sessionStorage.getItem", GuestAccount.SignedInAtKey).SetResult("1000");
        var page = await OpenAsync();
        await Storage.SetItemAsync(GuestAccount.SignOutMarkKey, new { Subject = "s1", At = 2000L },
            Xunit.TestContext.Current.CancellationToken);

        page.Find(".booking .btn-block").Click();

        Assert.Equal(0, Api.CallCount("POST /api/bookings"));
    }

    [Fact]
    public async Task Room_NotFound_OffersOtherRooms()
    {
        await SignInAsync();
        Api.On("GET /api/rooms/9", HttpStatusCode.NotFound, new { code = "not_found" });

        var page = Render<RoomPage>(p => p.Add(x => x.Id, 9));

        page.WaitForAssertion(() => Assert.Contains("This room isn't available.", page.Markup));
        Assert.Equal("rooms", page.Find(".empty-state a").GetAttribute("href"));
    }

    [Fact]
    public async Task Room_WhenThePriceCannotBeLoaded_ShowsAnErrorWithReference_AndRetries()
    {
        await SignInAsync();
        Api.On("GET /api/rooms/2", HttpStatusCode.OK, Info());
        Api.On("GET /api/rooms/2/quote", HttpStatusCode.InternalServerError, new { referenceId = "ref-3", detail = "SqlException" });
        Navigation.NavigateTo("/rooms/2" + Stay);
        var page = Render<RoomPage>(p => p.Add(x => x.Id, 2));

        page.WaitForAssertion(() => Assert.Contains("ref-3", page.Find(".booking [role=alert]").TextContent));
        Assert.DoesNotContain("SqlException", page.Markup);
        Assert.True(page.Find(".booking .btn-block").HasAttribute("disabled"));

        Api.On("GET /api/rooms/2/quote", HttpStatusCode.OK, QuoteOf());
        page.Find(".booking .banner-action button").Click();

        page.WaitForAssertion(() => Assert.Equal("397.65 USD", page.Find(".folio-total dd").TextContent));
    }

    [Fact]
    public async Task Room_ExpiredSession_MarksTheSessionEnded()
    {
        var account = await SignInAsync();
        Api.On("GET /api/rooms/2", HttpStatusCode.Unauthorized, "");

        Render<RoomPage>(p => p.Add(x => x.Id, 2));

        Assert.True(account.SessionEnded);
    }

    [Fact]
    public async Task Room_BackLink_KeepsTheDatesGuestsAndHotel()
    {
        var page = await OpenAsync(FromHotelSearch);

        Assert.Equal("rooms?hotelId=1&checkIn=2027-01-20&checkOut=2027-01-23&guests=2", page.Find(".back-link").GetAttribute("href"));
    }

    [Fact]
    public async Task Room_BackLink_AlsoKeepsTypeRateAndAmenityFilters()
    {
        var page = await OpenAsync(FromHotelSearch + "&typeId=6&maxRate=150&amenityIds=2&amenityIds=3");

        Assert.Equal("rooms?hotelId=1&checkIn=2027-01-20&checkOut=2027-01-23&guests=2&typeId=6&maxRate=150&amenityIds=2&amenityIds=3",
            page.Find(".back-link").GetAttribute("href"));
        page.Find("#check-out").Change("2027-01-24");
        Assert.Contains("typeId=6&maxRate=150&amenityIds=2&amenityIds=3", Navigation.Uri);
    }

    [Fact]
    public async Task Room_AVisitor_SignsInAndComesBackToTheSameRoomAndStay()
    {
        Navigation.NavigateTo("/rooms/2" + Stay);

        Render<AccountRouteView>(p => p.Add(x => x.RouteData,
            new RouteData(typeof(RoomPage), new Dictionary<string, object?> { ["Id"] = 2 })));

        Assert.EndsWith("login?returnUrl=%2Frooms%2F2%3FcheckIn%3D2027-01-20%26checkOut%3D2027-01-23%26guests%3D2", Navigation.Uri);
        Assert.Equal("/rooms/2" + Stay, BlazorWasm.Helpers.ReturnUrl.Local(Uri.UnescapeDataString(
            Navigation.Uri[(Navigation.Uri.IndexOf("returnUrl=", StringComparison.Ordinal) + 10)..])));
    }

    [Fact]
    public async Task Room_Keyboard_ControlsAreNativeAndInReadingOrder()
    {
        var page = await OpenAsync();

        // Native controls with labels: reachable and operable by keyboard without extra script.
        Assert.Equal(["check-in", "check-out", "guests"], page.FindAll(".booking input").Select(i => i.Id));
        foreach (var input in page.FindAll(".booking input"))
            Assert.NotNull(page.Find($"label[for={input.Id}]"));
        Assert.Equal("Your stay", page.Find(".date-range legend").TextContent);
        Assert.Equal("BUTTON", page.Find(".booking .btn-block").TagName);
        Assert.DoesNotContain("tabindex", page.Find(".booking .btn-block").OuterHtml);
        Assert.Equal(["h1", "h2", "h2", "h2"], page.FindAll("h1, h2").Select(h => h.TagName.ToLowerInvariant()));
    }
}
