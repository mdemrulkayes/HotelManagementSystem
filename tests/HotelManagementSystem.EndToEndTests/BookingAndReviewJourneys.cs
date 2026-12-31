using System.Text.Json;
using System.Text.RegularExpressions;
using HotelManagementSystem.EndToEndTests.Infrastructure;
using Microsoft.Playwright;
using static HotelManagementSystem.EndToEndTests.Infrastructure.AdminSite;
using static Microsoft.Playwright.Assertions;

namespace HotelManagementSystem.EndToEndTests;

/// <summary>
/// AC-RV (guest reviews page and review form), AC-S1 (My bookings), AC-M4-08 (admin bookings) and the admin reviews
/// page, with axe and keyboard checks. States that need a finished stay are answered by the browser (the API is covered
/// by the integration tests). The one real booking is an unpaid hold far ahead, released again at the end.
/// </summary>
public sealed class BookingAndReviewJourneys(BrowserFixture browser) : BrowserTest(browser)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    [Theory]
    [InlineData(1280)]
    [InlineData(360)]
    public async Task RV_the_reviews_page_shows_rating_and_reviews_and_has_no_axe_violation(int width)
    {
        var page = await GuestPageAsync();
        await page.SetViewportSizeAsync(width, 800);
        await StubAsync(page, "**/api/rooms/1/reviews**", """
            {"roomName":"E2E Stubbed Room","averageRating":4.5,"reviewCount":2,"reviews":{"items":[
              {"id":2,"firstName":"Ann","stars":5,"text":"Quiet and <b>clean</b>.","date":"2027-05-02T10:00:00Z"},
              {"id":1,"firstName":"Bob","stars":4,"text":"Good breakfast.","date":"2027-05-01T10:00:00Z"}],
              "page":1,"pageSize":10,"totalCount":2}}
            """);

        await page.GotoAsync("/rooms/1/reviews");

        await Expect(Heading(page, "Reviews of E2E Stubbed Room")).ToBeVisibleAsync();
        // A guest's text is shown as text, never as markup.
        await Expect(page.GetByText("Quiet and <b>clean</b>.")).ToBeVisibleAsync();
        await AssertNoAxeViolationsAsync(page);

        var back = page.GetByRole(AriaRole.Link, new() { Name = "Back to rooms" });
        await back.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(page).ToHaveURLAsync(new Regex(@"/rooms(\?.*)?$"));
    }

    [Fact]
    public async Task RV_the_reviews_of_a_room_that_does_not_exist_say_so_and_offer_the_other_rooms()
    {
        var page = await GuestPageAsync();

        await page.GotoAsync("/rooms/999999/reviews");

        await Expect(page.GetByText("This room isn't available.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "See other rooms" })).ToBeVisibleAsync();
        await AssertNoAxeViolationsAsync(page);
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(360)]
    public async Task S1_my_bookings_offers_cancel_and_review_and_the_dialog_works_by_keyboard(int width)
    {
        var page = await GuestPageAsync();
        var cancels = 0;
        page.Request += (_, request) => cancels += request.Url.EndsWith("/cancel", StringComparison.Ordinal) ? 1 : 0;
        await StubAsync(page, new Regex(@"/api/bookings(\?page=\d+)?$"), """
            {"items":[
              {"bookingId":900001,"reference":"HMS-900001","roomId":1,"roomName":"E2E Upcoming","hotelName":"E2E Hotel",
               "imageUrl":null,"checkIn":"2027-06-01","checkOut":"2027-06-03","guests":2,"nights":2,"nightlyRate":100,
               "subtotal":200,"taxPercent":10,"tax":20,"total":220,"currency":"USD","status":"confirmed",
               "refundState":"none","paymentReceived":true,"holdExpiresAt":null,"canCancel":true,
               "cancelByDate":"2027-05-30","cancelBlockedReason":null,"canReview":false,"reviewBlockedReason":null,
               "reviewStars":null,"createdAt":"2027-01-01T10:00:00Z"},
              {"bookingId":900002,"reference":"HMS-900002","roomId":1,"roomName":"E2E Finished","hotelName":"E2E Hotel",
               "imageUrl":null,"checkIn":"2026-06-01","checkOut":"2026-06-03","guests":1,"nights":2,"nightlyRate":100,
               "subtotal":200,"taxPercent":10,"tax":20,"total":220,"currency":"USD","status":"checkedOut",
               "refundState":"none","paymentReceived":true,"holdExpiresAt":null,"canCancel":false,
               "cancelByDate":"2026-05-30","cancelBlockedReason":null,"canReview":true,"reviewBlockedReason":null,
               "reviewStars":null,"createdAt":"2026-01-01T10:00:00Z"}],
             "page":1,"pageSize":20,"totalCount":2}
            """);
        // Sign in on a wide screen: on a narrow one the link sits in the menu.
        await SignInGuestAsync(page);
        await page.SetViewportSizeAsync(width, 800);
        await page.GotoAsync("/bookings");
        await Expect(Heading(page, "My bookings")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { NameRegex = new Regex("Write a review.*E2E Finished") })).ToBeVisibleAsync();
        await AssertNoAxeViolationsAsync(page);

        var cancel = page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("Cancel booking.*E2E Upcoming") });
        await cancel.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Cancel this booking?" });
        await Expect(dialog).ToContainTextAsync("220.00");
        await AssertNoAxeViolationsAsync(page);
        await page.Keyboard.PressAsync("Escape");

        // Closed without cancelling, and the focus is back where the person was.
        await Expect(dialog).ToBeHiddenAsync();
        await Expect(cancel).ToBeFocusedAsync();
        Assert.Equal(0, cancels);
    }

    [Fact]
    public async Task RV_the_review_form_names_what_is_missing_by_keyboard_and_posts_nothing()
    {
        var page = await GuestPageAsync();
        var posts = 0;
        page.Request += (_, request) => posts += request.Method == "POST" && request.Url.EndsWith("/review", StringComparison.Ordinal) ? 1 : 0;
        await StubAsync(page, "**/api/bookings/900002", """
            {"bookingId":900002,"reference":"HMS-900002","status":"checkedOut","refundState":"none","paymentReceived":true,
             "holdExpiresAt":null,"paymentUrl":null,"roomId":1,"roomName":"E2E Finished","hotelName":"E2E Hotel",
             "checkIn":"2026-06-01","checkOut":"2026-06-03","guests":1,"nights":2,"nightlyRate":100,"subtotal":200,
             "taxPercent":10,"tax":20,"total":220,"currency":"USD","canReview":true}
            """);
        await SignInGuestAsync(page);
        await page.GotoAsync("/bookings/900002/review");
        await Expect(Heading(page, "Review your stay")).ToBeVisibleAsync();
        var post = page.GetByRole(AriaRole.Button, new() { Name = "Post review" });
        await Expect(post).ToBeVisibleAsync();
        await AssertNoAxeViolationsAsync(page);

        await post.FocusAsync();
        await page.Keyboard.PressAsync("Enter");

        var summary = page.GetByRole(AriaRole.Alert).Filter(new() { HasText = "Check your review" });
        await Expect(summary).ToBeFocusedAsync();
        await Expect(summary.GetByRole(AriaRole.Link)).ToHaveCountAsync(2);
        await AssertNoAxeViolationsAsync(page);
        await summary.GetByRole(AriaRole.Link, new() { Name = "Write your review, up to 1000 characters." }).FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByLabel("Your review")).ToBeFocusedAsync();
        Assert.Equal(0, posts);
    }

    [Fact]
    public async Task RV_a_reviewed_stay_is_refused_before_the_form()
    {
        var page = await GuestPageAsync();
        await StubAsync(page, "**/api/bookings/900003", """
            {"bookingId":900003,"reference":"HMS-900003","status":"checkedOut","refundState":"none","paymentReceived":true,
             "holdExpiresAt":null,"paymentUrl":null,"roomId":1,"roomName":"E2E Finished","hotelName":"E2E Hotel",
             "checkIn":"2026-06-01","checkOut":"2026-06-03","guests":1,"nights":2,"nightlyRate":100,"subtotal":200,
             "taxPercent":10,"tax":20,"total":220,"currency":"USD","canReview":false,"reviewStars":4}
            """);
        await SignInGuestAsync(page);

        await page.GotoAsync("/bookings/900003/review");

        await Expect(page.GetByText("You've already reviewed this stay.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Post review" })).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData("?code=forged&state=forged")]
    [InlineData("")]
    public async Task UX_03_a_sign_in_return_that_belongs_to_nothing_says_so_and_offers_a_way_out(string query)
    {
        var page = await GuestPageAsync();

        await page.GotoAsync("/authentication/login-callback" + query);

        await Expect(Heading(page, "Sign-in didn't finish")).ToBeVisibleAsync(new() { Timeout = 20_000 });
        await Expect(page.GetByText("Try again").First).ToBeVisibleAsync();
        await Expect(page.GetByText("Go home").First).ToBeVisibleAsync();
    }

    [Fact]
    public async Task ID_01_back_on_the_provider_page_returns_to_the_page_the_guest_left()
    {
        var page = await GuestPageAsync();
        await page.GotoAsync("/rooms/1/reviews");
        await page.GetByRole(AriaRole.Link, new() { Name = "Sign in", Exact = true })
            .Or(page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true })).First.ClickAsync();
        var chooser = page.GetByRole(AriaRole.Link, new() { Name = "Continue with Keycloak" });
        var password = page.Locator("input[name=username]");
        await Expect(chooser.Or(password).First).ToBeVisibleAsync(new() { Timeout = 20_000 });
        if (await chooser.IsVisibleAsync()) await chooser.ClickAsync();
        await Expect(password).ToBeVisibleAsync(new() { Timeout = 20_000 });

        await page.GoBackAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToBeVisibleAsync(new() { Timeout = 20_000 });
        await Expect(password).ToHaveCountAsync(0);
        Assert.StartsWith(new Uri(page.Url).GetLeftPart(UriPartial.Authority), page.Url);
        Assert.DoesNotContain("/realms/", page.Url);
    }

    [Fact]
    public async Task RV_a_booking_that_is_not_the_callers_cannot_be_reviewed()
    {
        var page = await GuestPageAsync();
        await SignInGuestAsync(page);

        await page.GotoAsync("/bookings/999999/review");

        await Expect(page.GetByText("We couldn't find this booking.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Post review" })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task S1_a_held_booking_appears_in_my_bookings_and_in_the_admin_site_and_is_released()
    {
        var account = GuestSite.RequireGuest();
        var admin = RequireAdmin();
        var guest = await GuestPageAsync();
        await SignInGuestAsync(guest, account);
        var night = Today.AddDays(143);
        var stay = $"checkIn={night:yyyy-MM-dd}&checkOut={night.AddDays(1):yyyy-MM-dd}&guests=1";
        await guest.GotoAsync("/rooms?" + stay);
        var view = guest.GetByRole(AriaRole.Link, new() { NameRegex = new Regex("View room") });
        await Expect(view.First.Or(guest.GetByText("No rooms are listed for these dates."))).ToBeVisibleAsync();
        Assert.SkipWhen(await view.CountAsync() == 0, "No room is free on the night of this test.");
        await view.First.ClickAsync();
        var started = await GuestSite.ContinueToPaymentAsync(guest);
        Assert.SkipWhen(started.Status == 503, "The API has no Stripe key, so checkout cannot start.");
        using var body = JsonDocument.Parse(started.Body);
        var id = body.RootElement.GetProperty("bookingId").GetInt32();
        var reference = body.RootElement.GetProperty("reference").GetString()!;
        await guest.WaitForURLAsync(new Regex(@"^https://checkout\.stripe\.com/"), new() { Timeout = 60_000 });

        var released = false;
        try
        {
            await guest.GotoAsync("/bookings");
            var row = guest.GetByRole(AriaRole.Listitem).Filter(new() { HasText = reference });
            await Expect(row).ToContainTextAsync("Awaiting payment");
            await Expect(row.GetByRole(AriaRole.Link, new() { NameRegex = new Regex("Resume payment") })).ToBeVisibleAsync();
            await AssertNoAxeViolationsAsync(guest);

            await ReleaseAsync(guest, id);
            released = true;
            await guest.GotoAsync("/bookings");
            await Expect(row).ToContainTextAsync("Not completed");
        }
        finally
        {
            if (!released)
                await ReleaseAsync(guest, id);
        }

        var staff = await AdminPageAsync();
        await SignInAsync(staff, admin);
        await GotoAsync(staff, "/bookings");
        await Expect(Heading(staff, "Bookings")).ToBeVisibleAsync();
        // The list's axe check is in the theory below, so that a finding there does not hide the rest of the journey.
        await Expect(Row(staff, reference)).ToBeVisibleAsync();

        // The filters and the way into one booking work from the keyboard.
        var status = staff.GetByLabel("Status");
        await status.FocusAsync();
        await Expect(status).ToBeFocusedAsync();
        await status.SelectOptionAsync(new SelectOptionValue { Value = "Expired" });
        await Expect(Row(staff, reference)).ToBeVisibleAsync();
        var link = staff.GetByRole(AriaRole.Link, new() { Name = reference, Exact = true });
        await link.FocusAsync();
        await staff.Keyboard.PressAsync("Enter");

        await Expect(staff).ToHaveURLAsync(new Regex($"/bookings/{id}$"));
        await Expect(staff.GetByRole(AriaRole.Heading, new() { Level = 1, NameRegex = new Regex(Regex.Escape(reference)) })).ToBeVisibleAsync();
        await Expect(staff.GetByRole(AriaRole.Button, new() { Name = "Check in" })).ToHaveCountAsync(0);
        await AssertNoAxeViolationsAsync(staff);
    }

    [Theory]
    [InlineData("/bookings", "Bookings")]
    [InlineData("/bookings/999999", "Booking not found")]
    [InlineData("/reviews", "Reviews")]
    public async Task M4_08_the_admin_page_has_no_axe_violation_and_its_first_control_is_reached_by_keyboard(
        string path, string heading)
    {
        var page = await AdminPageAsync();
        await SignInAsync(page, RequireAdmin());

        await GotoAsync(page, path);

        await Expect(Heading(page, heading)).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Status).Or(page.GetByText("This booking does not exist.")).First).ToBeAttachedAsync();
        await AssertNoAxeViolationsAsync(page);
        await page.Keyboard.PressAsync("Tab");
        Assert.NotEqual("BODY", await page.EvaluateAsync<string>("() => document.activeElement.tagName"));
    }

    private static async Task ReleaseAsync(IPage guest, int id)
    {
        var abandoned = guest.WaitForResponseAsync(r => r.Url.EndsWith($"/api/bookings/{id}/abandon", StringComparison.Ordinal));
        await guest.GotoAsync($"/booking/{id}?cancelled=true");
        Assert.Equal(200, (await abandoned).Status);
    }

    private static Task SignInGuestAsync(IPage page) => SignInGuestAsync(page, GuestSite.RequireGuest());

    private static async Task SignInGuestAsync(IPage page, (string Email, string Password) account)
    {
        await page.GotoAsync("/");
        await GuestSite.SignInAsync(page, account);
    }

    /// <summary>The browser gets this answer instead of the API's, for states a test cannot make for real.</summary>
    private static Task StubAsync(IPage page, string address, string json) =>
        page.RouteAsync(address, route => route.FulfillAsync(Answer(json)));

    private static Task StubAsync(IPage page, Regex address, string json) =>
        page.RouteAsync(address, route => route.FulfillAsync(Answer(json)));

    private static RouteFulfillOptions Answer(string json) => new()
    {
        Status = 200,
        ContentType = "application/json",
        Headers = new Dictionary<string, string> { ["Access-Control-Allow-Origin"] = "*" },
        Body = json,
    };
}
