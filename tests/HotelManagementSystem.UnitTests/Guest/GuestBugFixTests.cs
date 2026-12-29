using System.Net;
using System.Text.Json;
using Bunit;
using Bunit.TestDoubles;
using Common.Contracts.Bookings;
using Common.Contracts.Catalog;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorWasm.Auth;
using HotelManagementSystem.BlazorWasm.Service;
using HotelManagementSystem.BlazorWasm.Shared;
using HotelManagementSystem.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Home = HotelManagementSystem.BlazorWasm.Pages.Home.Index;
using Profile = HotelManagementSystem.BlazorWasm.Pages.Profile;
using RoomPage = HotelManagementSystem.BlazorWasm.Pages.HotelRooms.RoomDetails;
using SearchPage = HotelManagementSystem.BlazorWasm.Pages.HotelRooms.Index;
using WritePage = HotelManagementSystem.BlazorWasm.Pages.Bookings.WriteReview;

namespace HotelManagementSystem.UnitTests.Guest;

/// <summary>One test or more for each bug of the exploratory test run (Q1-01 to Q1-08, Q2-01, Q2-02).</summary>
public class GuestBugFixTests : GuestContext
{
    private const string Stay = "?checkIn=2027-01-20&checkOut=2027-01-23&guests=2";

    private static readonly SearchOptions Options = new(
        [new HotelOption(1, "Harbour Hotel", new DateOnly(2027, 1, 12)), new HotelOption(2, "Hill Hotel", new DateOnly(2027, 1, 14))],
        [], []);

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private static BookingResult Booking(BookingStatus status, int guests = 2, int? stars = null) =>
        new(7, "HB-000007", status, RefundState.None, true, null, null, 2, "Sea View 2", "Harbour Hotel",
            new DateOnly(2027, 1, 20), new DateOnly(2027, 1, 23), guests, 3, 120.50m, 361.50m, 10m, 36.15m, 397.65m, "USD",
            CanReview: status == BookingStatus.CheckedOut && stars is null, ReviewStars: stars);

    private async Task<IRenderedComponent<RoomPage>> OpenRoomAsync(string query = Stay, ActiveHold? hold = null)
    {
        await SignInAsync();
        Api.On("GET /api/rooms/2", HttpStatusCode.OK, new RoomDetails(2, "Sea View 2", 1, "Harbour Hotel", "4 Quay Road",
            new DateOnly(2027, 1, 12), "Double", [], "A room.", 320m, 2, 120.50m, [], null, 0));
        Api.On("GET /api/rooms/2/quote", HttpStatusCode.OK, new Quote(2, new DateOnly(2027, 1, 20), new DateOnly(2027, 1, 23), 2,
            true, 3, 120.50m, 361.50m, 10m, 36.15m, 397.65m, "USD", 2, new DateOnly(2027, 1, 18), true, hold,
            new DateOnly(2027, 1, 12)));
        Navigation.NavigateTo("/rooms/2" + query);
        var page = Render<RoomPage>(p => p.Add(x => x.Id, 2));
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".folio:not([aria-busy])")));
        return page;
    }

    [Theory]
    [InlineData("operationCompleted", RemoteAuthenticationStatus.Failure)]
    [InlineData("success", RemoteAuthenticationStatus.Success)]
    [InlineData("failure", RemoteAuthenticationStatus.Failure)]
    public async Task Q1_01_AReturnThatMatchesNoSignIn_IsAFailedSignIn(string answer, RemoteAuthenticationStatus expected)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IJSRuntime>(new ProviderReturn(answer));
        services.AddSingleton<NavigationManager>(Navigation);
        services.AddHmsGuestAuthentication(new ApiSettings(new Uri("http://api.test/api/")), SignInSetup);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<IRemoteAuthenticationService<RemoteAuthenticationState>>()
            .CompleteSignInAsync(new() { Url = "http://site.test/authentication/login-callback" });

        Assert.Equal(expected, result.Status);
    }

    [Fact]
    public async Task Q1_02_TheSignInRoute_ReplacesItsHistoryEntry()
    {
        await Services.GetRequiredService<SignInService>().StartAsync("hotel", "/rooms/1/reviews", false);

        var history = Services.GetRequiredService<BunitNavigationManager>().History;
        var sent = history.First(h => h.State == NavigationState.Succeeded);
        Assert.EndsWith("authentication/login", sent.Uri);
        Assert.True(sent.Options.ReplaceHistoryEntry);
        Assert.Contains("rooms/1/reviews", sent.Options.HistoryEntryState);
        Assert.EndsWith("authentication/login", Navigation.Uri);
    }

    [Fact]
    public async Task Q1_03_BackToResults_DoesNotChooseAHotelForTheGuest()
    {
        var page = await OpenRoomAsync();

        Assert.Equal("rooms?checkIn=2027-01-20&checkOut=2027-01-23&guests=2", page.Find(".back-link").GetAttribute("href"));
    }

    [Fact]
    public void Q1_03_AResultOfAHotelSearch_CarriesThatHotelToTheRoom()
    {
        Api.On("GET /api/search-options", HttpStatusCode.OK, Options);
        Api.On("GET /api/rooms", HttpStatusCode.OK, new RoomSearchResult(new PagedResult<RoomSummary>(
            [new RoomSummary(2, "Sea View 2", 1, "Harbour Hotel", "Double", [], 2, null, 120.50m, 3, 361.50m, 10m, 36.15m,
                397.65m, "USD", null, 0)], 1, 10, 1), true));
        Navigation.NavigateTo("/rooms?hotelId=1&checkIn=2027-01-20&checkOut=2027-01-23&guests=2");

        var page = Render<SearchPage>();

        page.WaitForAssertion(() => Assert.Equal("rooms/2?hotelId=1&checkIn=2027-01-20&checkOut=2027-01-23&guests=2",
            page.Find(".room-price a").GetAttribute("href")));
    }

    [Fact]
    public async Task Q1_04_AReviewedStay_HasNoFormFromTheStart()
    {
        await SignInAsync();
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking(BookingStatus.CheckedOut, stars: 4));

        var page = Render<WritePage>(p => p.Add(x => x.Id, 7));

        page.WaitForAssertion(() => Assert.Equal("You've already reviewed this stay.", page.Find(".empty-state h2").TextContent));
        Assert.Empty(page.FindAll("form"));
    }

    [Fact]
    public async Task Q1_05_ResumingAHoldForFewerGuests_SaysHowManyItIsFor()
    {
        Api.On("GET /api/bookings/7", HttpStatusCode.OK, Booking(BookingStatus.Pending, guests: 1));

        var page = await OpenRoomAsync(hold: new ActiveHold(7, new DateTime(2027, 1, 12, 10, 30, 0, DateTimeKind.Utc)));

        Assert.Contains("Your held booking is for 1 guest.", page.Find("#held-guests").TextContent);
        Assert.Equal("booking/7", page.Find("#held-guests a").GetAttribute("href"));
        Assert.Equal("held-guests", page.Find(".booking .btn-block").GetAttribute("aria-describedby"));
    }

    [Fact]
    public void Q1_06_ASignedInPage_WithTheApiDown_SaysSoAndOffersTryAgain()
    {
        SignInSetup = new GuestSignInConfig(null, null);
        Navigation.NavigateTo("profile");

        var page = Render<AccountRouteView>(p => p.Add(x => x.RouteData,
            new RouteData(typeof(Profile), new Dictionary<string, object?>())));

        Assert.Contains("We can't reach the hotel service", page.Find("main [role=alert]").TextContent);
        Assert.DoesNotContain("Sign-in is unavailable", page.Markup);
        Assert.EndsWith("/profile", Navigation.Uri);
        page.Find("main [role=alert] button").Click();
        Assert.True(Services.GetRequiredService<BunitNavigationManager>().History.First().Options.ForceLoad);
    }

    [Fact]
    public void Q1_07_Home_WithoutAnAnswer_StartsOnTodayForOneNight()
    {
        Api.Fail("GET /api/search-options");

        var page = Render<Home>();

        page.WaitForAssertion(() => Assert.Equal("2027-01-12", page.Find("#check-in").GetAttribute("value")));
        Assert.Equal("2027-01-13", page.Find("#check-out").GetAttribute("value"));
    }

    [Theory]
    [InlineData("2027-01-11", "2027-01-13", "#check-in-error", "Check-in cannot be in the past.")]
    [InlineData("2027-01-20", "2027-02-20", "#check-out-error", "A stay can be at most 30 nights.")]
    public void Q1_08_Home_ChecksTheDatesAtTheField(string checkIn, string checkOut, string field, string message)
    {
        Api.On("GET /api/search-options", HttpStatusCode.OK, Options);
        var page = Render<Home>();
        page.WaitForAssertion(() => Assert.Equal("2027-01-12", page.Find("#check-in").GetAttribute("value")));
        var before = Navigation.Uri;

        page.Find("#check-in").Change(checkIn);
        page.Find("#check-out").Change(checkOut);
        page.Find("form").Submit();

        Assert.Contains(message, page.Find(field).TextContent);
        Assert.Equal(before, Navigation.Uri);
    }

    [Fact]
    public void Q1_08_Rooms_AnInputMistake_ShowsNoReference()
    {
        Api.On("GET /api/search-options", HttpStatusCode.OK, Options);
        Api.On("GET /api/rooms", HttpStatusCode.BadRequest,
            new { code = "validation_failed", detail = "Check-in cannot be in the past.", referenceId = "0af7651916cd" });
        Navigation.NavigateTo("/rooms?checkIn=2027-01-01&checkOut=2027-01-03&guests=1");

        var page = Render<SearchPage>();

        page.WaitForAssertion(() => Assert.Contains("Check your search", page.Find(".results").TextContent));
        Assert.DoesNotContain("0af7651916cd", page.Markup);
    }

    [Theory]
    [InlineData("Choose a date after check-in.", "")]
    [InlineData(null, "Check-out must be after check-in.")]
    public void Q2_01_CheckOutOnCheckInDay_IsSaidOnce(string? fieldError, string live)
    {
        var day = new DateOnly(2027, 1, 20);

        var range = Render<DateRange>(p => p.Add(x => x.CheckIn, day).Add(x => x.CheckOut, day)
            .Add(x => x.CheckOutError, fieldError));

        Assert.Equal(live, range.Find(".stay-nights").TextContent);
    }

    [Fact]
    public async Task Q2_02_TheBookingPanel_ShowsYourStayOnce_AndKeepsTheGroupName()
    {
        var page = await OpenRoomAsync();

        var legend = page.Find(".booking .date-range legend");
        Assert.Equal("Your stay", legend.TextContent);
        Assert.Equal("visually-hidden", legend.ClassName);
    }

    private sealed class ProviderReturn(string status) : IJSRuntime
    {
#pragma warning disable BL0016 // A fake of the browser: it does not throw.
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            ValueTask.FromResult(identifier == "AuthenticationService.completeSignIn"
                ? JsonSerializer.Deserialize<TValue>($$"""{"status":"{{status}}"}""", JsonSerializerOptions.Web)!
                : default!);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
#pragma warning restore BL0016
    }
}
