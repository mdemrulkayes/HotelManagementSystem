using System.Text.RegularExpressions;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using HotelManagementSystem.EndToEndTests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace HotelManagementSystem.EndToEndTests;

/// <summary>
/// AC-M7-01, AC-M2-03: the guest site's journeys against the running stack. Only the checkout journey creates anything
/// (a booking hold with Stripe's test key, released again at the end); the others need no data, except where a test
/// skips and says what it needs.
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
        await page.RouteAsync("**/api/rooms**", route => route.FulfillAsync(new()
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

        // To the provider chooser of this site, which remembers the room to return to; or straight to the provider.
        var chooser = page.GetByRole(AriaRole.Link, new() { Name = "Continue with Keycloak" });
        var providerPage = page.GetByRole(AriaRole.Button, new() { Name = "Sign In", Exact = true });
        await Expect(chooser.Or(providerPage)).ToBeVisibleAsync();
    }

    [Fact]
    public async Task M7_01_a_signed_in_guest_opens_room_details()
    {
        var page = await GuestPageAsync();
        await SignInAsync(page);
        var room = await OpenFirstRoomAsync(page);

        await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync(room);
        await Expect(Heading(page, "Your stay")).ToBeVisibleAsync();
        await Expect(page.GetByText(E2ESettings.Guest!.Value.Email)).ToBeVisibleAsync();
        // Not clicked: that would create a payment session.
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Continue to payment" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task M2_03_checkout_holds_the_room_opens_stripe_and_leaving_it_releases_the_hold()
    {
        var page = await GuestPageAsync();
        await SignInAsync(page);
        // A night far ahead, so that the hold never meets a stay somebody else is trying by hand.
        await OpenFirstRoomAsync(page, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(140));
        var started = await GuestSite.ContinueToPaymentAsync(page);

        Assert.SkipWhen(started.Status == 503, "The API has no Stripe key, so checkout cannot start.");
        Assert.Contains(started.Status, new[] { 200, 201 });
        using var body = System.Text.Json.JsonDocument.Parse(started.Body);
        var bookingId = body.RootElement.GetProperty("bookingId").GetInt32();
        // Stripe's hosted payment page opens (test mode). Nothing is paid here.
        await page.WaitForURLAsync(new Regex(@"^https://checkout\.stripe\.com/"), new() { Timeout = 60_000 });

        // Stripe's address for a guest who leaves the payment page. The page tells the API, which releases the hold.
        var abandon = page.WaitForRequestAsync(r => r.Method == "POST" && AbandonAddress().IsMatch(r.Url),
            new() { Timeout = 30_000 });
        await page.GotoAsync($"/booking/{bookingId}?cancelled=true");

        await abandon;
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Payment not completed" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Your room is booked" })).ToHaveCountAsync(0);
    }

    [GeneratedRegex(@"/api/bookings/\d+/abandon$", RegexOptions.IgnoreCase)]
    private static partial Regex AbandonAddress();

    [Theory]
    [InlineData("/", "Find a room for your stay")]
    [InlineData("/hotel/rooms", "Rooms")]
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
        var account = GuestSite.RequireGuest();
        await page.GotoAsync("/");
        await GuestSite.SignInAsync(page, account);
    }
    /// <returns>The name of the room that was opened.</returns>
    private static async Task<string> OpenFirstRoomAsync(IPage page, DateOnly? night = null)
    {
        if (night is { } from)
            await page.GotoAsync($"/rooms?guests=1&checkIn={from:yyyy-MM-dd}&checkOut={from.AddDays(1):yyyy-MM-dd}");
        else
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

    [GeneratedRegex(@"/rooms\?(?=.*checkIn=\d{4}-\d{2}-\d{2})(?=.*checkOut=\d{4}-\d{2}-\d{2})(?=.*guests=1)")]
    private static partial Regex RoomsAddress();

    }
