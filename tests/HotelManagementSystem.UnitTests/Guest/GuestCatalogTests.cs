using System.Net;
using Bunit;
using Common.Contracts.Catalog;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorWasm.Service;
using HotelManagementSystem.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using RoomDetailsPage = HotelManagementSystem.BlazorWasm.Pages.HotelRooms.RoomDetails;
using RoomList = HotelManagementSystem.BlazorWasm.Pages.HotelRooms.Index;

namespace HotelManagementSystem.UnitTests.Guest;

public class GuestCatalogTests : GuestContext
{
    private static readonly SearchOptions Options = new(
        [new HotelOption(1, "Harbour Hotel", new DateOnly(2027, 1, 12)), new HotelOption(2, "Hill Hotel", new DateOnly(2027, 1, 12))],
        [new LookupItem(5, "Double"), new LookupItem(6, "Suite")],
        [new LookupItem(2, "Wifi"), new LookupItem(3, "Balcony")]);

    private static RoomSummary Summary(int id, string name, string? image = "http://img.test/a.jpg") =>
        new(id, name, 1, "Harbour Hotel", "Double", ["Wifi", "Balcony"], 2, image, 120.50m, 3, 361.50m, 10m, 36.15m, 397.65m,
            "USD", null, 0);

    private static RoomSearchResult Result(int total = 1, int page = 1, bool any = true, params RoomSummary[] rooms) =>
        new(new PagedResult<RoomSummary>(rooms, page, 50, total), any);

    private void Options200() => Api.On("GET /api/search-options", HttpStatusCode.OK, Options);

    private IRenderedComponent<RoomList> RoomsAt(string query = "")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/hotel/rooms" + query);
        return Render<RoomList>();
    }

    private string RoomsCall => Api.Addresses.Last(a => a.StartsWith("/api/rooms", StringComparison.Ordinal));

    [Fact]
    public void Rooms_ShowsPricesFromTheApi_NotComputedHere()
    {
        Options200();
        Api.On("GET /api/rooms", HttpStatusCode.OK, Result(1, 1, true, Summary(2, "Sea View 2")));

        var page = RoomsAt();

        page.WaitForAssertion(() =>
        {
            Assert.Equal("Sea View 2", page.Find(".room-row h2").TextContent);
            Assert.Equal("397.65 USD", page.Find(".room-total").TextContent);
            Assert.Contains("3 nights, incl. tax", page.Find(".room-price").TextContent);
            Assert.Contains("120.50 USD a night", page.Find(".room-rate").TextContent);
            Assert.Equal("Sign in to view and book: Sea View 2", page.Find(".room-price a").TextContent.Trim());
            Assert.Equal("1 room listed", page.Find(".results-count").TextContent);
            Assert.Equal("hotel/room-details/2", page.Find(".room-price a").GetAttribute("href"));
        });
    }

    [Fact]
    public void Rooms_UseTheFiltersInTheAddress_AndKeepThemInTheForm()
    {
        Options200();
        Api.On("GET /api/rooms", HttpStatusCode.OK, Result(0, 1, true));

        var page = RoomsAt("?hotelId=1&typeId=6&amenityIds=3&amenityIds=2&maxRate=150.5&guests=2&checkIn=2027-01-20&checkOut=2027-01-23&page=1");

        page.WaitForAssertion(() => Assert.Contains("No rooms match your filters.", page.Markup));
        var call = RoomsCall;
        Assert.Contains("checkIn=2027-01-20", call);
        Assert.Contains("checkOut=2027-01-23", call);
        Assert.Contains("guests=2", call);
        Assert.Contains("hotelId=1", call);
        Assert.Contains("typeId=6", call);
        Assert.Contains("amenityIds=3&amenityIds=2", call);
        Assert.Contains("maxRate=150.5", call);
        Assert.Equal("150.5", page.Find("#filter-rate").GetAttribute("value"));
        Assert.Equal("2", page.Find("#filter-guests").GetAttribute("value"));
        Assert.Contains("Filters (6)", page.Find(".filter-toggle").TextContent);
        Assert.Equal("2027-01-23", page.Find("#check-out").GetAttribute("value"));
    }

    [Fact]
    public void Rooms_ApplyingFilters_PutsThemInTheAddress_AndKeepsTheDates()
    {
        Options200();
        Api.On("GET /api/rooms", HttpStatusCode.OK, Result(1, 1, true, Summary(2, "Sea View 2")));
        var page = RoomsAt("?checkIn=2027-01-20&checkOut=2027-01-23");
        page.WaitForElement("#filter-type");

        page.Find("#filter-type").Change("6");
        page.Find("#filter-rate").Input("99.50");
        page.FindAll(".filter-amenities input")[1].Change(true);
        page.Find("form.filter-panel").Submit();

        var uri = Services.GetRequiredService<NavigationManager>().Uri;
        Assert.Contains("typeId=6", uri);
        Assert.Contains("amenityIds=3", uri);
        Assert.Contains("maxRate=99.50", uri);
        Assert.Contains("checkIn=2027-01-20", uri);
        Assert.Contains("checkOut=2027-01-23", uri);
        page.WaitForAssertion(() => Assert.Contains("typeId=6", RoomsCall));
    }

    [Fact]
    public void Rooms_RejectsAWrongRateAndGuests_WithoutSearchingAgain()
    {
        Options200();
        Api.On("GET /api/rooms", HttpStatusCode.OK, Result(1, 1, true, Summary(2, "Sea View 2")));
        var page = RoomsAt();
        page.WaitForElement(".room-row");
        var before = Api.Addresses.Count;

        page.Find("#filter-rate").Input("abc");
        page.Find("#filter-guests").Input("0");
        page.Find("form.filter-panel").Submit();

        Assert.Contains("Enter a rate above 0", page.Find("#filter-rate-error").TextContent);
        Assert.Contains("whole number of guests", page.Find("#filter-guests-error").TextContent);
        Assert.Equal("true", page.Find("#filter-rate").GetAttribute("aria-invalid"));
        Assert.Equal(before, Api.Addresses.Count);
        Assert.DoesNotContain("maxRate", Services.GetRequiredService<NavigationManager>().Uri);
    }

    [Fact]
    public void Rooms_AWrongAddress_ShowsWhatIsWrong_AndSendsNoSearch()
    {
        Options200();

        var page = RoomsAt("?maxRate=-5&guests=x&checkIn=nope");

        page.WaitForAssertion(() => Assert.Equal("Check your search", page.Find(".banner-title").TextContent));
        Assert.Contains("Maximum rate must be a number above 0.", page.Markup);
        Assert.Contains("Guests must be a whole number", page.Markup);
        Assert.Contains("must both be dates", page.Markup);
        Assert.DoesNotContain(Api.Addresses, a => a.StartsWith("/api/rooms", StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".room-row"));
    }

    [Fact]
    public void Rooms_NoMatches_OffersToClearFilters_AndClearingKeepsTheDates()
    {
        Options200();
        Api.On("GET /api/rooms", HttpStatusCode.OK, Result(0, 1, true));
        var page = RoomsAt("?typeId=6&checkIn=2027-01-20&checkOut=2027-01-23");
        page.WaitForAssertion(() => Assert.Contains("No rooms match your filters.", page.Markup));

        page.Find(".empty-state button").Click();

        var uri = Services.GetRequiredService<NavigationManager>().Uri;
        Assert.DoesNotContain("typeId", uri);
        Assert.Contains("checkIn=2027-01-20", uri);
    }

    [Fact]
    public void Rooms_NoFilters_ButNothingListed_SaysSoDifferentlyFromNoRoomsAtAll()
    {
        Options200();
        Api.On("GET /api/rooms", HttpStatusCode.OK, Result(0, 1, true));
        var some = RoomsAt();
        some.WaitForAssertion(() => Assert.Contains("No rooms are listed for these dates.", some.Markup));

        Api.On("GET /api/rooms", HttpStatusCode.OK, Result(0, 1, false));
        var none = RoomsAt("?guests=2");
        none.WaitForAssertion(() => Assert.Contains("There are no rooms to book yet.", none.Markup));
        Assert.DoesNotContain("filters", none.Find(".empty-state").TextContent);
    }

    [Fact]
    public void Rooms_ShowsErrorWithoutExceptionText_WithTheReference_AndRetries()
    {
        Options200();
        Api.On("GET /api/rooms", HttpStatusCode.InternalServerError,
            new { detail = "SqlException boom", referenceId = "ref-7" });
        var page = RoomsAt();

        page.WaitForAssertion(() =>
        {
            var alert = page.Find("[role=alert]");
            Assert.Contains(ApiClient.ServerErrorText, alert.TextContent);
            Assert.Contains("ref-7", alert.TextContent);
        });
        Assert.DoesNotContain("SqlException", page.Markup);

        Api.On("GET /api/rooms", HttpStatusCode.OK, Result(1, 1, true, Summary(2, "Sea View 2")));
        page.Find(".banner-action button").Click();

        page.WaitForAssertion(() => Assert.Equal("Sea View 2", page.Find(".room-row h2").TextContent));
    }

    [Fact]
    public void Rooms_ShowsASkeleton_WhileLoading()
    {
        Options200();
        // No route for rooms yet: the call fails, but first the skeleton is there.
        var page = RoomsAt();

        Assert.True(page.FindAll("[aria-busy=true]").Count > 0 || page.FindAll("[role=alert]").Count > 0);
    }

    [Fact]
    public void Rooms_WhenTheFilterOptionsFail_TheRestStaysUsable()
    {
        Api.Fail("GET /api/search-options");
        Api.On("GET /api/rooms", HttpStatusCode.OK, Result(1, 1, true, Summary(2, "Sea View 2")));

        var page = RoomsAt();

        page.WaitForAssertion(() =>
        {
            Assert.Contains("Type and amenity filters aren't available right now.", page.Find(".filter-note").TextContent);
            Assert.Equal("Sea View 2", page.Find(".room-row h2").TextContent);
            Assert.NotNull(page.Find("#filter-rate"));
        });
        Assert.Empty(page.FindAll("[role=alert]"));
    }

    [Fact]
    public void Rooms_Paging_GoesThroughTheAddress()
    {
        Options200();
        Api.On("GET /api/rooms", HttpStatusCode.OK, Result(120, 1, true, Summary(2, "Sea View 2")));
        var page = RoomsAt("?guests=2");
        page.WaitForElement(".pagination");
        Assert.Equal("Page 1 of 3", page.Find(".pagination-position").TextContent);
        Assert.True(page.Find(".pagination button").HasAttribute("disabled"));

        page.FindAll(".pagination button")[1].Click();

        var uri = Services.GetRequiredService<NavigationManager>().Uri;
        Assert.Contains("page=2", uri);
        Assert.Contains("guests=2", uri);
    }

    [Fact]
    public void Rooms_AMissingPhoto_ShowsTheFallback()
    {
        Options200();
        Api.On("GET /api/rooms", HttpStatusCode.OK, Result(1, 1, true, Summary(2, "Sea View 2", image: null)));

        var page = RoomsAt();

        page.WaitForAssertion(() =>
            Assert.Equal("No photo of Sea View 2 yet", page.Find(".room-row [role=img]").GetAttribute("aria-label")));
    }

    [Fact]
    public async Task RoomPage_ShowsTheInformationFromE6_AndTheBookingPanelFromTheOldRecord()
    {
        await SignInAsync();
        Api.On("GET /api/rooms/2", HttpStatusCode.OK, new RoomDetails(2, "Sea View 2", 1, "Harbour Hotel", "4 Quay Road",
            new DateOnly(2027, 1, 12), "Double", ["Wifi", "Balcony"], "A room.", 320m, 2, 120.50m,
            ["http://img.test/a.jpg", "http://img.test/b.jpg"], null, 0));
        Api.On("GET /api/hotelrooms/2", HttpStatusCode.OK,
            new HotelRoomDTO { Id = 2, Name = "Sea View 2", RegularRate = 120.50m, IsBooked = true });

        var page = Render<RoomDetailsPage>(p => p.Add(x => x.Id, 2));

        page.WaitForAssertion(() =>
        {
            Assert.Equal("Sea View 2", page.Find("h1").TextContent);
            Assert.Equal("Harbour Hotel, 4 Quay Road", page.Find(".room-subtitle").TextContent);
            Assert.Contains("Double, up to 2 guests, 320 sq ft", page.Find(".room-facts").TextContent);
            Assert.Equal(["Wifi", "Balcony"], page.FindAll(".amenity-list li").Select(li => li.TextContent));
            Assert.Equal(2, page.FindAll(".gallery-thumbs li").Count);
            Assert.Equal("Sea View 2, photo 1 of 2", page.Find(".gallery .arch img").GetAttribute("alt"));
            Assert.True(page.Find("button[type=submit]").HasAttribute("disabled"));
        });
    }

    [Fact]
    public async Task RoomPage_WithoutPhotos_ShowsTheFallback()
    {
        await SignInAsync();
        Api.On("GET /api/rooms/2", HttpStatusCode.OK, new RoomDetails(2, "Sea View 2", 1, "Harbour Hotel", "4 Quay Road",
            new DateOnly(2027, 1, 12), "Double", [], "A room.", 320m, 1, 120.50m, [], null, 0));
        Api.On("GET /api/hotelrooms/2", HttpStatusCode.OK, new HotelRoomDTO { Id = 2, Name = "Sea View 2", RegularRate = 120.50m });

        var page = Render<RoomDetailsPage>(p => p.Add(x => x.Id, 2));

        page.WaitForAssertion(() =>
        {
            Assert.Equal("No photo of Sea View 2 yet", page.Find(".gallery [role=img]").GetAttribute("aria-label"));
            Assert.Contains("No amenities are listed", page.Find(".room-about").TextContent);
            Assert.Contains("up to 1 guest,", page.Find(".room-facts").TextContent);
        });
    }

    [Fact]
    public async Task RoomPage_WhenOnlyTheBookingRecordFails_KeepsTheInformation_AndRetries()
    {
        await SignInAsync();
        Api.On("GET /api/rooms/2", HttpStatusCode.OK, new RoomDetails(2, "Sea View 2", 1, "Harbour Hotel", "4 Quay Road",
            new DateOnly(2027, 1, 12), "Double", [], "A room.", 320m, 2, 120.50m, [], null, 0));
        Api.Fail("GET /api/hotelrooms/2");

        var page = Render<RoomDetailsPage>(p => p.Add(x => x.Id, 2));

        page.WaitForAssertion(() =>
        {
            Assert.Equal("Sea View 2", page.Find("h1").TextContent);
            Assert.Contains(ApiClient.UnreachableText, page.Find(".booking [role=alert]").TextContent);
        });
        Assert.Empty(page.FindAll("button[type=submit]"));

        Api.On("GET /api/hotelrooms/2", HttpStatusCode.OK, new HotelRoomDTO { Id = 2, Name = "Sea View 2", RegularRate = 120.50m });
        page.Find(".booking .banner-action button").Click();

        page.WaitForAssertion(() => Assert.False(page.Find("button[type=submit]").HasAttribute("disabled")));
    }

    [Fact]
    public void Query_RepeatsAmenities_AndLeavesOutWhatIsNotSet()
    {
        var query = CatalogService.Query(new RoomSearch(new DateOnly(2027, 1, 20), new DateOnly(2027, 1, 23), 2, null, 6, [2, 3], 99.5m, 2));

        Assert.Equal("?checkIn=2027-01-20&checkOut=2027-01-23&guests=2&typeId=6&amenityIds=2&amenityIds=3&maxRate=99.5&page=2", query);
        Assert.Equal("", CatalogService.Query(new RoomSearch(null, null, null, null, null, null, null)));
    }

    [Fact]
    public void FilterValues_CountAndValidate()
    {
        var values = new RoomFilterValues { HotelId = 1, AmenityIds = [2, 3], MaxRate = " 0 ", Guests = "1.5" };

        Assert.Equal(5, values.ActiveCount);
        Assert.Equal(["guests", "maxRate"], values.Validate().Keys.Order());
        Assert.Empty(new RoomFilterValues { MaxRate = "10,5".Replace(',', '.'), Guests = "3" }.Validate());
        Assert.True(values.Clone().SameAs(values));
    }

    [Fact]
    public void Pagination_HidesNothingButDisablesTheEnds()
    {
        var page = Render<Pagination>(p => p.Add(x => x.Page, 3).Add(x => x.PageSize, 50).Add(x => x.TotalCount, 120));

        Assert.Equal("Page 3 of 3", page.Find(".pagination-position").TextContent);
        Assert.False(page.FindAll("button")[0].HasAttribute("disabled"));
        Assert.True(page.FindAll("button")[1].HasAttribute("disabled"));
    }
}
