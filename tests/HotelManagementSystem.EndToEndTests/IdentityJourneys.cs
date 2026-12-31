using System.Diagnostics;
using System.Text.RegularExpressions;
using HotelManagementSystem.EndToEndTests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace HotelManagementSystem.EndToEndTests;

/// <summary>
/// AC-ID-01, AC-M5-06, AC-S3-01, AC-ID-08, AC-ID-09: sign-in, sign-out and the profile on the guest site, through the
/// real provider page. The demo user of the realm is used and never changed, except for its phone number.
/// </summary>
public sealed partial class IdentityJourneys(BrowserFixture browser) : BrowserTest(browser)
{
    [Fact]
    public async Task ID_01_a_guest_signs_in_at_the_provider_returns_to_the_page_they_left_and_signs_out()
    {
        var account = GuestSite.RequireGuest();
        var page = await GuestPageAsync();
        await page.GotoAsync("/hotel/rooms");
        await Expect(GuestSite.HeaderSignIn(page)).ToBeVisibleAsync();

        await GuestSite.SignInAsync(page, account);

        // Back where the person was, not on the home page.
        await Expect(page).ToHaveURLAsync(RoomsAddress());
        await Expect(GuestSite.AccountMenu(page)).ToContainTextAsync("Demo User");

        await GuestSite.SignOutAsync(page);

        await Expect(page.GetByText("You're signed out.")).ToBeVisibleAsync();
        await Expect(GuestSite.HeaderSignIn(page)).ToBeVisibleAsync();
        await Expect(GuestSite.AccountMenu(page)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task M5_06_a_protected_page_needs_sign_in_again_after_sign_out()
    {
        var account = GuestSite.RequireGuest();
        var page = await GuestPageAsync();
        await page.GotoAsync("/hotel/rooms");
        await GuestSite.SignInAsync(page, account);
        await page.GotoAsync("/profile");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Profile", Exact = true })).ToBeVisibleAsync();

        await GuestSite.SignOutAsync(page);
        await Expect(GuestSite.HeaderSignIn(page)).ToBeVisibleAsync();
        await page.GotoAsync("/profile");

        // The provider's session ended too: the page asks for sign-in, it does not show the profile.
        await GuestSite.ChooseKeycloakAsync(page);
        await KeycloakPage.ExpectSignInPageAsync(page);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Profile", Exact = true })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task ID_01_a_signed_out_visitor_on_the_profile_page_is_sent_to_sign_in_without_a_long_wait()
    {
        var page = await GuestPageAsync();
        // The first load downloads the WebAssembly runtime; the check is about the redirect, not about that.
        await page.GotoAsync("/");
        await Expect(GuestSite.HeaderSignIn(page)).ToBeVisibleAsync();
        var clock = Stopwatch.StartNew();

        await page.GotoAsync("/profile");

        var chooser = page.GetByRole(AriaRole.Link, new() { Name = "Continue with Keycloak" });
        var providerPage = page.GetByRole(AriaRole.Button, new() { Name = "Sign In", Exact = true });
        await Expect(chooser.Or(providerPage)).ToBeVisibleAsync(new() { Timeout = 7_000 });
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(8), $"Sign-in was offered after {clock.Elapsed.TotalSeconds:0.#} s.");
    }

    [Fact]
    public async Task ID_01_the_guest_site_offers_register_and_the_register_page_opens_the_provider_registration()
    {
        var page = await GuestPageAsync();
        await page.GotoAsync("/");

        var register = page.GetByRole(AriaRole.Link, new() { Name = "Register", Exact = true });
        await Expect(register).ToBeVisibleAsync();
        await register.ClickAsync();

        // Straight to the provider's registration form, or to its chooser when several providers allow it.
        var chooser = page.GetByRole(AriaRole.Link, new() { Name = "Continue with Keycloak" });
        var form = page.GetByRole(AriaRole.Button, new() { Name = "Register", Exact = true });
        await Expect(chooser.Or(form)).ToBeVisibleAsync();
        if (await chooser.CountAsync() > 0)
            await chooser.ClickAsync();
        // The provider's registration form (its password comes on the next page).
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Register", Exact = true })).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Email")).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Username")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task ID_01_a_wrong_password_stays_on_the_provider_page_and_says_so()
    {
        var account = GuestSite.RequireGuest();
        var page = await GuestPageAsync();
        await page.GotoAsync("/hotel/rooms");
        await GuestSite.HeaderSignIn(page).ClickAsync();
        await GuestSite.ChooseKeycloakAsync(page);

        await KeycloakPage.SubmitAsync(page, account.Email, "Wrong!Pass1-" + Guid.NewGuid().ToString("N"));

        await Expect(page.GetByText("Invalid username or password")).ToBeVisibleAsync();
        await KeycloakPage.ExpectSignInPageAsync(page);
    }

    [Fact]
    public async Task S3_01_the_profile_shows_name_and_email_as_read_only_saves_a_phone_and_links_to_the_provider()
    {
        var account = GuestSite.RequireGuest();
        var page = await GuestPageAsync();
        await page.GotoAsync("/profile");
        await GuestSite.ChooseKeycloakAsync(page);
        await KeycloakPage.SubmitAsync(page, account.Email, account.Password);

        // Back on the page the person asked for.
        await Expect(page).ToHaveURLAsync(ProfileAddress());
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Profile", Exact = true })).ToBeVisibleAsync();
        await Expect(page.GetByText(account.Email)).ToBeVisibleAsync();
        await Expect(page.Locator("dd").GetByText("Demo User")).ToBeVisibleAsync();
        // Only the phone can be edited.
        await Expect(page.GetByRole(AriaRole.Textbox)).ToHaveCountAsync(1);
        var account_link = page.GetByRole(AriaRole.Link, new() { NameRegex = ProviderAccountText() });
        await Expect(account_link).ToHaveAttributeAsync("href", ProviderAccountAddress());

        var phone = "+1 555 01" + Random.Shared.Next(10, 99);
        await page.GetByLabel("Phone").FillAsync(phone);
        await page.GetByRole(AriaRole.Button, new() { Name = "Save phone" }).ClickAsync();
        await Expect(page.GetByText("Phone number saved.")).ToBeVisibleAsync();

        // It is stored, not only shown: a new load of the page reads it back.
        await page.ReloadAsync();
        await Expect(page.GetByLabel("Phone")).ToHaveValueAsync(phone);
    }

    // The room list puts the default stay into the address.
    [GeneratedRegex(@"/hotel/rooms(\?.*)?$")]
    private static partial Regex RoomsAddress();

    [GeneratedRegex("/profile$")]
    private static partial Regex ProfileAddress();

    [GeneratedRegex("Manage password and account", RegexOptions.IgnoreCase)]
    private static partial Regex ProviderAccountText();

    [GeneratedRegex("/realms/[^/]+/account")]
    private static partial Regex ProviderAccountAddress();
}
