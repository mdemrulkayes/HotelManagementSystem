using System.Text;
using System.Text.RegularExpressions;
using HotelManagementSystem.EndToEndTests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace HotelManagementSystem.EndToEndTests;

/// <summary>
/// AC-ID-01, AC-M5-06, AC-M2-03, AC-S3-01: the admin site signs in at the provider, admits staff only, and offers no
/// registration.
/// </summary>
public sealed partial class AdminJourneys(BrowserFixture browser) : BrowserTest(browser)
{
    private static (string Email, string Password) RequireAdmin()
    {
        var account = E2ESettings.Admin;
        Assert.SkipWhen(account is null,
            "No admin account: set HMS_E2E_ADMIN_USER_EMAIL and HMS_E2E_ADMIN_USER_PASSWORD to the demo admin of the realm.");
        return account!.Value;
    }

    private static ILocator SignInButton(IPage page) =>
        page.GetByRole(AriaRole.Button, new() { NameRegex = SignInText() });

    /// <summary>From the admin sign-in page to the provider and back, as a person with these credentials.</summary>
    private static async Task SignInAsync(IPage page, (string Email, string Password) account)
    {
        await InteractiveAsync(page, () => page.GotoAsync("/login"));
        await SignInButton(page).ClickAsync();
        await KeycloakPage.SubmitAsync(page, account.Email, account.Password);
    }

    /// <summary>The pages are prerendered: clicking before the circuit is alive would be lost.</summary>
    private static async Task InteractiveAsync(IPage page, Func<Task> navigate)
    {
        var interactive = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.WebSocket += (_, socket) => socket.FrameReceived += (_, frame) =>
        {
            if (frame.Binary is { } bytes && Encoding.UTF8.GetString(bytes).Contains("JS.RenderBatch"))
                interactive.TrySetResult();
        };
        await navigate();
        await interactive.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ID_01_a_signed_out_visitor_is_sent_to_the_sign_in_page_which_offers_no_registration()
    {
        var page = await AdminPageAsync();

        await page.GotoAsync("/hotel-rooms");

        await Expect(page).ToHaveURLAsync(SignInAddress());
        await Expect(SignInButton(page)).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { NameRegex = RegisterText() })).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Button, new() { NameRegex = RegisterText() })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task S3_03_another_person_who_signs_in_over_a_live_session_gets_an_own_session()
    {
        var admin = RequireAdmin();
        Assert.SkipWhen(E2ESettings.Guest is null, "No guest account is configured.");
        var page = await AdminPageAsync();
        await SignInAsync(page, E2ESettings.Guest!.Value);
        await Expect(SignInButton(page)).ToHaveCountAsync(0);
        await page.WaitForURLAsync(url => url.StartsWith(E2ESettings.AdminUrl!, StringComparison.Ordinal));
        var before = await SessionAsync(page);

        // The provider forgets the first person; the browser keeps the session cookie of this site.
        await page.Context.ClearCookiesAsync(new() { NameRegex = new Regex("^(?!hms-admin)") });
        await page.GotoAsync("/auth/signin?provider=keycloak&returnUrl=/hotel-rooms");
        await KeycloakPage.SubmitAsync(page, admin.Email, admin.Password);

        await Expect(page).ToHaveURLAsync(RoomsAddress());
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Rooms", Exact = true })).ToBeVisibleAsync();

        // The key of the first session, as an attacker who planted it would use it, opens nothing.
        var other = await AdminPageAsync();
        await other.Context.AddCookiesAsync([new() { Name = "hms-admin", Value = before, Url = E2ESettings.AdminUrl }]);
        await other.GotoAsync("/hotel-rooms");
        await Expect(other).ToHaveURLAsync(SignInAddress());

        static async Task<string> SessionAsync(IPage page) =>
            (await page.Context.CookiesAsync()).Single(c => c.Name == "hms-admin").Value;
    }

    [Fact]
    public async Task ID_01_the_demo_admin_signs_in_reaches_the_dashboard_and_signs_out()
    {
        var account = RequireAdmin();
        var page = await AdminPageAsync();

        await SignInAsync(page, account);

        // An Admin lands on the dashboard (ux.md, slice 6).
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Dashboard", Exact = true })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Navigation, new() { Name = "Main" }).GetByText("Demo Admin")).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).First.ClickAsync();

        // M5-06: afterwards a protected page needs sign-in again, and the provider asks again.
        await page.GotoAsync("/hotel-rooms");
        await Expect(page).ToHaveURLAsync(SignInAddress());
        await SignInButton(page).ClickAsync();
        await KeycloakPage.ExpectSignInPageAsync(page);
    }

    [Fact]
    public async Task M2_03_the_demo_user_signs_in_but_the_admin_site_says_access_denied()
    {
        var account = RequireGuestAccount();
        var page = await AdminPageAsync();

        await SignInAsync(page, account);

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Access denied", Exact = true })).ToBeVisibleAsync();
        await Expect(page.GetByText("This account can't use the admin site.")).ToBeVisibleAsync();
        // No staff page opens for this person, whatever address is typed.
        await page.GotoAsync("/hotel-rooms");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Access denied", Exact = true })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Rooms", Exact = true })).ToHaveCountAsync(0);
    }

    private static (string Email, string Password) RequireGuestAccount() => GuestSite.RequireGuest();

    [GeneratedRegex("sign ?in|log ?in", RegexOptions.IgnoreCase)]
    private static partial Regex SignInText();

    [GeneratedRegex("regist|sign ?up|create an account", RegexOptions.IgnoreCase)]
    private static partial Regex RegisterText();

    [GeneratedRegex("/login(\\?.*)?$")]
    private static partial Regex SignInAddress();

    [GeneratedRegex("/hotel-rooms$")]
    private static partial Regex RoomsAddress();
}
