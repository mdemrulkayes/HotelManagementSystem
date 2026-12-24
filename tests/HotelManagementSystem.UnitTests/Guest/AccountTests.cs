using System.Net;
using Bunit;
using Common.Contracts.Accounts;
using HotelManagementSystem.BlazorWasm;
using HotelManagementSystem.BlazorWasm.Auth;
using HotelManagementSystem.BlazorWasm.Service;
using HotelManagementSystem.BlazorWasm.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Login = HotelManagementSystem.BlazorWasm.Pages.Authentication.Login;
using Profile = HotelManagementSystem.BlazorWasm.Pages.Profile;
using Registration = HotelManagementSystem.BlazorWasm.Pages.Authentication.Registration;

namespace HotelManagementSystem.UnitTests.Guest;

public class AccountTests : GuestContext
{
    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private IRenderedComponent<AccountRouteView> Route<TPage>() where TPage : IComponent =>
        Render<AccountRouteView>(p => p.Add(x => x.RouteData,
            new RouteData(typeof(TPage), new Dictionary<string, object?>())));

    [Fact]
    public async Task Menu_OfASignedInPerson_HasProfileAndSignOut()
    {
        await SignInAsync();

        var header = Render<MainLayout>().Find("header");

        Assert.Contains("Ann Guest", header.TextContent);
        Assert.Contains("Profile", header.TextContent);
        Assert.Contains("Sign out", header.TextContent);
        Assert.DoesNotContain("Register", header.TextContent);
        Assert.DoesNotContain("My bookings", header.TextContent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Menu_OfAVisitor_OffersRegisterOnlyWhenTheProviderDoes(bool registration)
    {
        SignInSetup = Setup(Provider("hotel", "Hotel ID", registration));

        var header = Render<MainLayout>().Find("header");

        Assert.Contains("Sign in", header.TextContent);
        Assert.Equal(registration, header.TextContent.Contains("Register"));
    }

    [Fact]
    public void SignIn_WithTwoProviders_OffersBothAndKeepsTheReturnAddress()
    {
        SignInSetup = Setup(Provider("hotel", "Hotel ID"), Provider("google", "Google", false));
        Navigation.NavigateTo("login?returnUrl=%2Fprofile");

        var links = Render<Login>().FindAll("a.btn");

        Assert.Equal(["Continue with Hotel ID", "Continue with Google"], links.Select(a => a.TextContent));
        Assert.Equal("sign-in/google?returnUrl=%2Fprofile", links[1].GetAttribute("href"));
    }

    [Fact]
    public void SignInAndRegister_WithOneProvider_GoStraightToIt()
    {
        Render<Login>();
        Assert.EndsWith("sign-in/hotel?returnUrl=%2F", Navigation.Uri);

        Render<Registration>();
        Assert.EndsWith("sign-in/hotel?returnUrl=%2F&register=true", Navigation.Uri);
    }

    [Fact]
    public void SignIn_SaysSo_WhenNothingIsSetUp()
    {
        SignInSetup = Setup();

        Assert.Contains("Sign-in isn't set up.", Render<Login>().Markup);
    }

    [Fact]
    public void SignIn_WithAnUnreachableProvider_KeepsBrowsingOpen()
    {
        Probe.Reachable = false;

        var page = Render<SignIn>(p => p.Add(x => x.Key, "hotel"));

        Assert.Contains("Sign-in is unavailable right now.", page.Find("[role=alert]").TextContent);
        Assert.Contains(page.FindAll("a"), a => a.TextContent == "Browse rooms");
    }

    [Fact]
    public void ProtectedPage_SendsAVisitorToSignInAndBack()
    {
        Navigation.NavigateTo("profile");

        Route<Profile>();

        Assert.EndsWith("login?returnUrl=%2Fprofile", Navigation.Uri);
    }

    [Theory]
    [InlineData(LinkStatus.EmailUnverified, "isn't verified with Hotel ID")]
    [InlineData(LinkStatus.LinkedElsewhere, "linked to a different sign-in")]
    public async Task ProtectedPage_OfABlockedPerson_ExplainsAndShowsNothing(LinkStatus status, string text)
    {
        await SignInAsync(Person(status));

        var page = Route<Profile>();

        Assert.Contains(text, page.Find("main").TextContent);
        Assert.Contains("Sign out", page.Find("main").TextContent);
        Assert.Empty(page.FindAll("#phone"));
        Assert.Empty(page.FindAll(".banner"));
        Assert.DoesNotContain("we'll email", page.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BookingPage_WithoutTheRole_IsRefused()
    {
        await SignInAsync(Person(roles: "Admin"));

        var page = Route<BlazorWasm.Pages.Bookings.BookingStatusPage>();

        Assert.Contains("You don't have access to this page", page.Markup);
    }

    [Fact]
    public async Task SessionEnd_RemovesTheProtectedPage_AndOffersSignIn()
    {
        await SignInAsync();
        var page = Route<Profile>();
        Assert.NotEmpty(page.FindAll("#phone"));

        await page.InvokeAsync(Services.GetRequiredService<SessionMonitor>().MarkEnded);

        Assert.Empty(page.FindAll("#phone"));
        Assert.Contains("Your session ended.", page.Find("[role=alert]").TextContent);
        Assert.Contains("Sign in", page.Find("[role=alert]").TextContent);
    }

    [Fact]
    public async Task Profile_ShowsTheAccount_AndSavesThePhone()
    {
        await SignInAsync(Person(phone: "+1 555 0100"));
        Api.On("PUT /api/me/phone", HttpStatusCode.OK, Person(phone: "+1 555 0111"));
        var page = Render<Profile>();

        Assert.Contains("ann@example.test", page.Find(".account-facts").TextContent);
        Assert.Equal("+1 555 0100", page.Find("#phone").GetAttribute("value"));
        Assert.Equal("_blank", page.Find(".account-link").GetAttribute("target"));
        page.Find("#phone").Change("+1 555 0111");
        page.Find("form").Submit();

        page.WaitForAssertion(() => Assert.Contains("Phone number saved.", page.Markup));
        Assert.Equal("""{"phone":"\u002B1 555 0111"}""", Api.Calls.Single(c => c.Route == "PUT /api/me/phone").Body);
    }

    [Fact]
    public async Task Profile_ShowsARefusedPhoneOnTheField()
    {
        await SignInAsync();
        Api.On("PUT /api/me/phone", HttpStatusCode.BadRequest,
            new { detail = "Use 5 to 32 digits, spaces or + - ( ) .", code = "validation_failed" });
        var page = Render<Profile>();

        page.Find("#phone").Change("abc");
        page.Find("form").Submit();

        page.WaitForAssertion(() => Assert.Equal("true", page.Find("#phone").GetAttribute("aria-invalid")));
        Assert.Contains("Use 5 to 32 digits", page.Markup);
        Assert.DoesNotContain("saved", page.Markup);
    }

    [Fact]
    public async Task ADamagedStoredSession_IsRemoved_AndTheSiteStillStarts()
    {
        Auth.Failure = new JSException("Unexpected token");
        var account = Services.GetRequiredService<GuestAccount>();
        await Storage.SetItemAsStringAsync("UserDetails", "{broken", Xunit.TestContext.Current.CancellationToken);

        await account.Initialize();

        Assert.False(account.IsSignedIn);
        Assert.False(await Storage.ContainKeyAsync("UserDetails", Xunit.TestContext.Current.CancellationToken));
        Assert.Contains(JSInterop.Invocations["sessionStorage.removeItem"],
            call => (string)call.Arguments[0]! == "oidc.user:https://hotel.test:hms-guest");
    }

    [Fact]
    public async Task Start_RemovesWhatTheOldCheckoutKeptInTheBrowser()
    {
        await Storage.SetItemAsync("OrderDetails", new { Id = 1 }, Xunit.TestContext.Current.CancellationToken);
        await Storage.SetItemAsync("InitialRoomBookingInfo", new { TotalDay = 1 }, Xunit.TestContext.Current.CancellationToken);

        await SignInAsync();

        Assert.False(await Storage.ContainKeyAsync("OrderDetails", Xunit.TestContext.Current.CancellationToken));
        Assert.False(await Storage.ContainKeyAsync("InitialRoomBookingInfo", Xunit.TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SignOut_TellsOtherTabs()
    {
        var account = await SignInAsync();

        await account.SignOutAsync(Services.GetRequiredService<SignInService>());

        Assert.True(await Storage.ContainKeyAsync(GuestAccount.SignOutMarkKey, Xunit.TestContext.Current.CancellationToken));
        Assert.EndsWith("authentication/logout", Navigation.Uri);
    }
}
