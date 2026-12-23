using System.Text.RegularExpressions;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using HotelManagementSystem.EndToEndTests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace HotelManagementSystem.EndToEndTests;

/// <summary>
/// AC-M7-01: the guest site's existing journeys against the running stack. They create nothing and need no data,
/// except where a test skips and says what it needs.
/// </summary>
public sealed partial class GuestJourneys(BrowserFixture browser) : BrowserTest(browser)
{
    private const string NoRooms =
        "The stack lists no room. Slice 1 seeds none; add one in the admin site to run this journey.";

    [Fact]
    public async Task M7_01_home_searches_and_shows_the_room_list()
    {
        var page = await GuestPageAsync();
        await page.GotoAsync("/");
        await Expect(Heading(page, "Find a room for your stay")).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Check-in")).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Check-out")).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Search rooms" }).ClickAsync();

        await Expect(page).ToHaveURLAsync(RoomsAddress());
        await ExpectRoomListLoadedAsync(page);
    }

    [Fact]
    public async Task M2_10_a_server_failure_shows_a_generic_message_with_the_reference()
    {
        var page = await GuestPageAsync();
        // The stack is not broken on purpose: the browser gets the answer a failing API would give.
        await page.RouteAsync("**/api/hotelrooms", route => route.FulfillAsync(new()
        {
            Status = 500,
            ContentType = "application/problem+json",
            Headers = new Dictionary<string, string> { ["Access-Control-Allow-Origin"] = "*" },
            Body = """{"status":500,"code":"server_error","detail":"SqlException boom","referenceId":"ref-e2e-1"}""",
        }));

        await page.GotoAsync("/hotel/rooms");

        var alert = page.GetByRole(AriaRole.Alert).Filter(new() { HasText = "ref-e2e-1" });
        await Expect(alert).ToContainTextAsync("Something went wrong on our side. Try again.");
        await Expect(alert).Not.ToContainTextAsync("SqlException");
    }

    [Fact]
    public async Task M7_01_an_anonymous_visitor_is_sent_to_sign_in_before_room_details()
    {
        var page = await GuestPageAsync();
        await page.GotoAsync("/hotel/rooms");
        await ExpectRoomListLoadedAsync(page);
        var view = page.GetByRole(AriaRole.Link, new() { Name = "Sign in to view and book" });
        Assert.SkipWhen(await view.CountAsync() == 0, NoRooms);

        await view.First.ClickAsync();

        await Expect(page).ToHaveURLAsync(SignInAddressWithReturn());
        await Expect(Heading(page, "Sign in")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task M7_01_a_signed_in_guest_opens_room_details()
    {
        var page = await GuestPageAsync();
        await SignInAsync(page);
        var room = await OpenFirstRoomAsync(page);

        await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync(room);
        await Expect(Heading(page, "Your stay")).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Email")).ToHaveValueAsync(E2ESettings.Guest!.Value.Email);
        // Not clicked: that would create a payment session.
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Continue to payment" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task M7_01_a_wrong_sign_in_shows_the_reason_and_stays()
    {
        var page = await GuestPageAsync();
        await page.GotoAsync("/login");

        await page.GetByLabel("Email").FillAsync($"nobody-{Guid.NewGuid():N}@example.test");
        await page.GetByLabel("Password").FillAsync("Wrong!Pass1");
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Alert).Filter(new() { HasText = "Username and password does not match" }))
            .ToBeVisibleAsync();
        await Expect(page).ToHaveURLAsync(SignInAddress());
    }

    [Theory]
    [InlineData("/", "Find a room for your stay")]
    [InlineData("/hotel/rooms", "Rooms")]
    [InlineData("/login", "Sign in")]
    public async Task Accessibility_the_public_page_has_no_axe_violation(string path, string heading)
    {
        var page = await GuestPageAsync();
        await page.GotoAsync(path);
        await Expect(Heading(page, heading)).ToBeVisibleAsync();
        if (path == "/hotel/rooms")
            await ExpectRoomListLoadedAsync(page);

        await AssertNoViolationsAsync(page);
    }

    [Fact]
    public async Task Accessibility_room_details_has_no_axe_violation()
    {
        var page = await GuestPageAsync();
        await SignInAsync(page);
        await OpenFirstRoomAsync(page);
        await Expect(Heading(page, "Your stay")).ToBeVisibleAsync();

        await AssertNoViolationsAsync(page);
    }

    private static ILocator Heading(IPage page, string name) =>
        page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true });

    /// <summary>Rooms or the empty state, never an error or a skeleton.</summary>
    private static async Task ExpectRoomListLoadedAsync(IPage page)
    {
        await Expect(Heading(page, "Rooms")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Sign in to view and book" })
                .Or(page.GetByRole(AriaRole.Link, new() { Name = "View room" }))
                .Or(Heading(page, "There are no rooms to book yet.")).First)
            .ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
    }

    private static async Task SignInAsync(IPage page)
    {
        var account = E2ESettings.Guest;
        Assert.SkipWhen(account is null,
            "No guest account: set HMS_E2E_USER_EMAIL and HMS_E2E_USER_PASSWORD to a confirmed account.");

        await page.GotoAsync("/login");
        await page.GetByLabel("Email").FillAsync(account!.Value.Email);
        await page.GetByLabel("Password").FillAsync(account.Value.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
        await Expect(page).Not.ToHaveURLAsync(SignInAddress());
    }

    /// <returns>The name of the room that was opened.</returns>
    private static async Task<string> OpenFirstRoomAsync(IPage page)
    {
        await page.GetByRole(AriaRole.Link, new() { Name = "Rooms", Exact = true }).ClickAsync();
        await ExpectRoomListLoadedAsync(page);
        var view = page.GetByRole(AriaRole.Link, new() { Name = "View room" });
        Assert.SkipWhen(await view.CountAsync() == 0, NoRooms);

        var row = page.GetByRole(AriaRole.Listitem).Filter(new() { Has = view }).First;
        var name = await row.GetByRole(AriaRole.Heading).InnerTextAsync();
        await row.GetByRole(AriaRole.Link).ClickAsync();
        return name;
    }

    private static async Task AssertNoViolationsAsync(IPage page)
    {
        var result = await page.RunAxe(new AxeRunOptions
        {
            RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"] },
        });

        Assert.True(result.Violations.Length == 0, string.Join('\n', result.Violations.Select(v =>
            $"{v.Id} ({v.Impact}): {v.Help} at {string.Join(", ", v.Nodes.Select(n => n.Target.ToString()))}")));
    }

    [GeneratedRegex("/hotel/rooms$")]
    private static partial Regex RoomsAddress();

    [GeneratedRegex("/login$")]
    private static partial Regex SignInAddress();

    [GeneratedRegex("/login\\?returnUrl=.*room-details")]
    private static partial Regex SignInAddressWithReturn();
}
