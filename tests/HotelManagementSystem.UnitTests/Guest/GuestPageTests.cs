using System.Net;
using Bunit;
using Common.Contracts.Catalog;
using HotelManagementSystem.BlazorWasm.Service;
using HotelManagementSystem.BlazorWasm.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Home = HotelManagementSystem.BlazorWasm.Pages.Home.Index;

namespace HotelManagementSystem.UnitTests.Guest;

public class GuestPageTests : GuestContext
{
    private static readonly SearchOptions Options = new(
        [new HotelOption(1, "Harbour Hotel", new DateOnly(2027, 1, 12)), new HotelOption(2, "Hill Hotel", new DateOnly(2027, 1, 14))],
        [], []);

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    [Fact]
    public void Layout_SaysSo_WhenThereIsNoApiAddress()
    {
        Services.AddSingleton(new ApiSettings((Uri?)null));

        Assert.Contains("can't reach the hotel service", Render<MainLayout>().Find("[role=alert]").TextContent);
    }

    [Fact]
    public void Home_StartsOnTheEarliestHotelToday_FromTheServer_NotTheBrowser()
    {
        Api.On("GET /api/search-options", HttpStatusCode.OK, Options);

        var page = Render<Home>();

        page.WaitForAssertion(() =>
        {
            Assert.Equal("2027-01-12", page.Find("#check-in").GetAttribute("value"));
            Assert.Equal("2027-01-13", page.Find("#check-out").GetAttribute("value"));
            Assert.Equal("1", page.Find("#stay-guests").GetAttribute("value"));
            Assert.Contains("1 night", page.Find(".stay-nights").TextContent);
        });
        Assert.Equal(["Any", "Harbour Hotel", "Hill Hotel"], page.FindAll("#stay-hotel option").Select(o => o.TextContent));
    }

    [Fact]
    public void Home_MovesCheckOutAfterCheckIn_AndSearchesWithDatesAndGuestsInTheAddress()
    {
        Api.On("GET /api/search-options", HttpStatusCode.OK, Options);
        var page = Render<Home>();
        page.WaitForAssertion(() => Assert.Equal("2027-01-12", page.Find("#check-in").GetAttribute("value")));

        page.Find("#check-in").Change("2027-01-20");
        Assert.Equal("2027-01-21", page.Find("#check-out").GetAttribute("value"));
        Assert.Contains("Check-out moved to Thu 21 Jan 2027", page.Find(".stay-nights").TextContent);
        page.Find("#check-out").Change("2027-01-23");
        Assert.Contains("3 nights", page.Find(".stay-nights").TextContent);
        page.Find("#stay-guests").Input("2");
        page.Find("#stay-hotel").Change("2");

        page.Find("form").Submit();

        Assert.EndsWith("rooms?hotelId=2&checkIn=2027-01-20&checkOut=2027-01-23&guests=2", Uri);
    }

    [Fact]
    public void Home_SetsTheEarliestDayOfTheChosenHotel_AsTheLimit()
    {
        Api.On("GET /api/search-options", HttpStatusCode.OK, Options);
        var page = Render<Home>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#check-in")));
        Assert.Null(page.Find("#check-in").GetAttribute("min"));

        page.Find("#stay-hotel").Change("2");

        Assert.Equal("2027-01-14", page.Find("#check-in").GetAttribute("min"));
    }

    [Fact]
    public void Home_DoesNotSearch_WithCheckOutOnCheckInDay_OrNoGuests()
    {
        Api.On("GET /api/search-options", HttpStatusCode.OK, Options);
        var page = Render<Home>();
        page.WaitForAssertion(() => Assert.Equal("2027-01-12", page.Find("#check-in").GetAttribute("value")));

        page.Find("#check-out").Change("2027-01-12");
        page.Find("#stay-guests").Input("0");
        page.Find("form").Submit();

        Assert.Contains("Choose a date after check-in.", page.Find("#check-out-error").TextContent);
        Assert.Contains("whole number of guests", page.Find("#stay-guests-error").TextContent);
        Assert.DoesNotContain("rooms?", Uri);
    }

    [Fact]
    public void Home_WhenTheHotelsFailToLoad_TheSearchStillWorks()
    {
        Api.Fail("GET /api/search-options");

        var page = Render<Home>();

        page.WaitForAssertion(() => Assert.Equal(["Any"], page.FindAll("#stay-hotel option").Select(o => o.TextContent)));
        Assert.Empty(page.FindAll("[role=alert]"));
        page.Find("#check-in").Change("2027-01-20");
        page.Find("#check-out").Change("2027-01-22");
        page.Find("form").Submit();

        Assert.EndsWith("rooms?checkIn=2027-01-20&checkOut=2027-01-22&guests=1", Uri);
    }
}
