using System.Net;
using Bunit;
using Common.Contracts.Accounts;
using Common.Contracts.Bookings;
using HotelManagementSystem.BlazorWasm.Auth;
using Common.Contracts.Rooms;
using HotelManagementSystem.BlazorWasm.Service;
using HotelManagementSystem.BlazorWasm.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Home = HotelManagementSystem.BlazorWasm.Pages.Home.Index;
using RoomDetails = HotelManagementSystem.BlazorWasm.Pages.HotelRooms.RoomDetails;
using RoomList = HotelManagementSystem.BlazorWasm.Pages.HotelRooms.Index;
using Success = HotelManagementSystem.BlazorWasm.Pages.Stripe.Success_payment;

namespace HotelManagementSystem.UnitTests.Guest;

public class GuestPageTests : GuestContext
{
    private static HotelRoomDTO Room(bool booked = false) => new()
    {
        Id = 2, Name = "Sea View 2", RegularRate = 120.50m, Occupancy = 2, SqrFt = 320, Details = "A room.",
        IsBooked = booked, HotelRoomImages = []
    };

    [Fact]
    public void Layout_SaysSo_WhenThereIsNoApiAddress()
    {
        Services.AddSingleton(new ApiSettings((Uri?)null));

        Assert.Contains("can't reach the hotel service", Render<MainLayout>().Find("[role=alert]").TextContent);
    }

    [Fact]
    public async Task Home_MovesCheckOutAfterCheckIn_AndStoresTheStay()
    {
        var page = Render<Home>();
        Assert.Contains("1 night", page.Find(".stay-nights").TextContent);

        page.Find("#check-in").Change("2027-01-20");
        Assert.Equal("2027-01-21", page.Find("#check-out").GetAttribute("value"));
        page.Find("#check-out").Change("2027-01-23");
        Assert.Contains("3 nights", page.Find(".stay-nights").TextContent);

        page.Find("form").Submit();

        var stay = await Storage.GetItemAsync<BlazorWasm.Models.ViewModels.HomeModelVm>(
            "InitialRoomBookingInfo", Xunit.TestContext.Current.CancellationToken);
        Assert.Equal(3, stay!.TotalDay);
        Assert.EndsWith("hotel/rooms", Services.GetRequiredService<NavigationManager>().Uri);
    }

    [Fact]
    public void Home_DoesNotSearch_WithCheckOutOnCheckInDay()
    {
        var page = Render<Home>();

        page.Find("#check-out").Change("2027-01-12");

        Assert.True(page.Find("button[type=submit]").HasAttribute("disabled"));
        Assert.Contains("after check-in", page.Find(".stay-nights").TextContent);
    }

    [Fact]
    public void Rooms_ShowsErrorWithoutExceptionText_AndRetries()
    {
        Api.Fail("GET /api/hotelrooms");
        var page = Render<RoomList>();

        page.WaitForAssertion(() => Assert.Contains(ApiClient.UnreachableText, page.Find("[role=alert]").TextContent));
        Assert.DoesNotContain("secret", page.Markup);

        Api.On("GET /api/hotelrooms", HttpStatusCode.OK, new[] { Room() });
        page.Find(".banner-action button").Click();

        page.WaitForAssertion(() =>
        {
            Assert.Equal("Sea View 2", page.Find(".room-row h2").TextContent);
            Assert.Equal("120.50 USD", page.Find(".room-total").TextContent);
            Assert.Equal("Sign in to view and book: Sea View 2", page.Find(".room-price a").TextContent.Trim());
        });
    }

    [Fact]
    public void Rooms_ShowsAnEmptyState()
    {
        Api.On("GET /api/hotelrooms", HttpStatusCode.OK, Array.Empty<HotelRoomDTO>());

        var page = Render<RoomList>();

        page.WaitForAssertion(() => Assert.Contains("There are no rooms to book yet.", page.Markup));
    }

    [Fact]
    public async Task RoomPage_TotalFollowsTheDates_AndAFailedCheckoutKeepsTheForm()
    {
        await SignInAsync();
        Api.On("GET /api/hotelrooms/2", HttpStatusCode.OK, Room());
        Api.On("POST /api/StripePayment", HttpStatusCode.ServiceUnavailable,
            new { detail = "Payment is not available right now.", referenceId = "ref-9" });
        var page = Render<RoomDetails>(p => p.Add(x => x.Id, 2));
        page.WaitForElement("#check-out");
        Assert.Contains("Ann Guest", page.Find(".booked-for").TextContent);

        page.Find("#check-out").Change("2027-01-15");
        page.WaitForAssertion(() => Assert.Equal("361.50 USD", page.Find(".folio-total dd").TextContent));

        page.Find("form").Submit();

        page.WaitForAssertion(() =>
        {
            Assert.Contains("Payment is not available right now.", page.Find("[role=alert]").TextContent);
            Assert.Contains("ref-9", page.Find("[role=alert]").TextContent);
            Assert.Contains("Ann Guest", page.Find(".booked-for").TextContent);
        });
        Assert.Contains("\"amount\":362", Api.Calls.Single(c => c.Route == "POST /api/StripePayment").Body);
        Assert.DoesNotContain(Api.Calls, c => c.Route.Contains("roomorder"));
    }

    [Fact]
    public async Task RoomPage_Missing_AndBookedRooms()
    {
        await SignInAsync();
        Api.On("GET /api/hotelrooms/9", HttpStatusCode.NotFound, new { errorMessage = "Room details not found" });
        Api.On("GET /api/hotelrooms/2", HttpStatusCode.OK, Room(booked: true));

        var missing = Render<RoomDetails>(p => p.Add(x => x.Id, 9));
        var booked = Render<RoomDetails>(p => p.Add(x => x.Id, 2));

        missing.WaitForAssertion(() => Assert.Contains("This room isn't available.", missing.Markup));
        booked.WaitForAssertion(() => Assert.True(booked.Find("button[type=submit]").HasAttribute("disabled")));
    }

    [Fact]
    public async Task RoomPage_ExpiredSession_MarksTheSessionEnded()
    {
        var account = await SignInAsync();
        Api.On("GET /api/hotelrooms/2", HttpStatusCode.Unauthorized, "");

        Render<RoomDetails>(p => p.Add(x => x.Id, 2));

        Assert.True(account.SessionEnded);
    }

    [Fact]
    public async Task RoomPage_AfterSignOutInAnotherTab_StartsNoCheckout()
    {
        JSInterop.Setup<string?>("sessionStorage.getItem", GuestAccount.SignedInAtKey).SetResult("1000");
        var account = await SignInAsync();
        Api.On("GET /api/hotelrooms/2", HttpStatusCode.OK, Room());
        var page = Render<RoomDetails>(p => p.Add(x => x.Id, 2));
        page.WaitForElement("#check-out");

        await Storage.SetItemAsync(GuestAccount.SignOutMarkKey, new { Subject = "s1", At = 2000L },
            Xunit.TestContext.Current.CancellationToken);
        page.Find("form").Submit();

        page.WaitForAssertion(() => Assert.True(account.SessionEnded));
        Assert.DoesNotContain(Api.Calls, c => c.Route == "POST /api/StripePayment");
        Assert.Contains(JSInterop.Invocations["sessionStorage.removeItem"],
            call => (string)call.Arguments[0]! == "oidc.user:https://hotel.test:hms-guest");
    }

    [Fact]
    public void SuccessPage_WithNothingStored_SaysSo()
    {
        var page = Render<Success>();

        page.WaitForAssertion(() => Assert.Equal("Booking not found", page.Find("h1").TextContent));
        Assert.Empty(Api.Calls);
    }

    [Fact]
    public async Task SuccessPage_WhenConfirmingFails_KeepsTheOrderAndDoesNotClaimSuccess()
    {
        await SignInAsync();
        await Storage.SetItemAsync("OrderDetails", new RoomOrderDTO { Id = 10 }, Xunit.TestContext.Current.CancellationToken);
        Api.Fail("POST /api/roomorder/10/verify");

        var page = Render<Success>();

        page.WaitForAssertion(() => Assert.Equal("We couldn't check your booking", page.Find("h1").TextContent));
        Assert.DoesNotContain("is booked", page.Markup);
        Assert.NotNull(await Storage.GetItemAsync<RoomOrderDTO>("OrderDetails", Xunit.TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SuccessPage_VerifiesTheOrderOnce_AndForgetsIt()
    {
        await SignInAsync();
        await Storage.SetItemAsync("OrderDetails", new RoomOrderDTO { Id = 10 }, Xunit.TestContext.Current.CancellationToken);
        Api.On("POST /api/roomorder/10/verify", HttpStatusCode.OK, new RoomOrderDTO { Id = 10 });

        var page = Render<Success>();

        page.WaitForAssertion(() => Assert.Equal("Your room is booked", page.Find("h1").TextContent));
        Assert.Single(Api.Calls, c => c.Route == "POST /api/roomorder/10/verify");
        Assert.Null(await Storage.GetItemAsync<RoomOrderDTO>("OrderDetails", Xunit.TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SuccessPage_WithADamagedStoredOrder_RemovesIt()
    {
        await Storage.SetItemAsStringAsync("OrderDetails", "{not json", Xunit.TestContext.Current.CancellationToken);

        var page = Render<Success>();

        page.WaitForAssertion(() => Assert.Equal("Booking not found", page.Find("h1").TextContent));
        Assert.False(await Storage.ContainKeyAsync("OrderDetails", Xunit.TestContext.Current.CancellationToken));
    }
}
