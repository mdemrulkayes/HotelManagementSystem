using System.Text.RegularExpressions;
using HotelManagementSystem.EndToEndTests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace HotelManagementSystem.EndToEndTests;

/// <summary>
/// AC-AM-03, AC-S4-01, AC-S4-02, AC-HT-02, AC-AM-02, AC-M5-14: search filters, photos and room details on the guest
/// site, read-only against the demo hotels (two hotels, four rooms).
/// </summary>
public sealed partial class CatalogueGuestJourneys(BrowserFixture browser) : BrowserTest(browser)
{
    private const string DemoMissing = "The stack does not hold the demo rooms (Cactus Single, Garden Double): start it with Seed__Demo.";

    private static ILocator Filters(IPage page) => page.GetByRole(AriaRole.Form, new() { Name = "Filter rooms" });

    /// <summary>Hotel, dates and guests are in the search bar above the list; type, rate and amenities are filters.</summary>
    private static ILocator Search(IPage page) => page.GetByRole(AriaRole.Search, new() { Name = "Find a room" });

    private static async Task SearchForGuestsAsync(IPage page, string guests)
    {
        await Search(page).GetByLabel("Guests").FillAsync(guests);
        await Search(page).GetByRole(AriaRole.Button, new() { Name = "Search rooms" }).ClickAsync();
    }

    private static ILocator RoomHeading(IPage page, string name) =>
        page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true });

    private static ILocator Count(IPage page) => page.GetByRole(AriaRole.Status).Filter(new() { HasTextRegex = RoomsListed() });

    /// <summary>On a narrow screen the filters sit behind a button; on a wide one they are always open.</summary>
    private static async Task OpenFiltersAsync(IPage page)
    {
        var toggle = Filters(page).GetByRole(AriaRole.Button, new() { NameRegex = FiltersButton() });
        if (await toggle.IsVisibleAsync() && await toggle.GetAttributeAsync("aria-expanded") == "false")
            await toggle.ClickAsync();
        await Expect(Filters(page).GetByLabel("Room type")).ToBeVisibleAsync();
    }

    private static async Task OpenResultsAsync(IPage page, string query = "")
    {
        // Nights far ahead: the demo rooms must be free, whatever is booked around today.
        var night = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(170);
        var stay = $"checkIn={night:yyyy-MM-dd}&checkOut={night.AddDays(1):yyyy-MM-dd}";
        await page.GotoAsync("/hotel/rooms" + (query.Length == 0 ? "?" : query + "&") + stay);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Rooms", Exact = true })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { NameRegex = ViewRoom() }).First).ToBeVisibleAsync();
    }

    private static async Task ExpectFilterValuesAsync(IPage page, string type, bool pool, string guests)
    {
        await OpenFiltersAsync(page);
        var form = Filters(page);
        await Expect(form.GetByLabel("Room type")).ToHaveValueAsync(new Regex(type == "Any" ? "^$" : "^\\d+$"));
        await Expect(form.GetByLabel("Room type").Locator("option:checked")).ToHaveTextAsync(type);
        if (pool)
            await Expect(form.GetByLabel("Pool access")).ToBeCheckedAsync();
        else
            await Expect(form.GetByLabel("Pool access")).Not.ToBeCheckedAsync();
        await Expect(Search(page).GetByLabel("Guests")).ToHaveValueAsync(guests);
    }

    [Fact]
    public async Task AM_03_filters_live_in_the_address_and_survive_reload_back_and_sign_in()
    {
        var account = GuestSite.RequireGuest();
        var page = await GuestPageAsync();
        await OpenResultsAsync(page);
        Assert.SkipWhen(await RoomHeading(page, "Cactus Single").CountAsync() == 0, DemoMissing);
        await Expect(RoomHeading(page, "Garden Double")).ToBeVisibleAsync();
        await OpenFiltersAsync(page);

        var form = Filters(page);
        await form.GetByLabel("Room type").SelectOptionAsync(new SelectOptionValue { Label = "Standard" });
        await form.GetByLabel("Pool access").CheckAsync();
        await form.GetByRole(AriaRole.Button, new() { Name = "Show rooms" }).ClickAsync();

        // The address says what is filtered: one value each, the amenity as a repeated parameter.
        await Expect(page).ToHaveURLAsync(FilteredAddress());
        var filtered = page.Url;
        Assert.Matches(@"typeId=\d+", filtered);
        Assert.Matches(@"amenityIds=\d+", filtered);
        Assert.Matches(@"guests=1(&|$)", filtered);
        await Expect(RoomHeading(page, "Cactus Single")).ToBeVisibleAsync();
        await Expect(RoomHeading(page, "Garden Double")).ToHaveCountAsync(0);
        await Expect(RoomHeading(page, "Harbour Suite")).ToHaveCountAsync(0);
        await Expect(Count(page)).ToHaveTextAsync("1 room listed");
        await AdminSite.ShotAsync(page, "guest-results-filtered");

        // Reload: the same address gives the same filters and the same rooms.
        await page.ReloadAsync();
        await Expect(RoomHeading(page, "Cactus Single")).ToBeVisibleAsync();
        await Expect(page).ToHaveURLAsync(filtered);
        await ExpectFilterValuesAsync(page, "Standard", pool: true, "1");
        await Expect(Count(page)).ToHaveTextAsync("1 room listed");

        // Back leaves the filters; forward brings them again.
        await page.GoBackAsync();
        await Expect(RoomHeading(page, "Garden Double")).ToBeVisibleAsync();
        await ExpectFilterValuesAsync(page, "Any", pool: false, "1");
        await page.GoForwardAsync();
        await Expect(RoomHeading(page, "Garden Double")).ToHaveCountAsync(0);
        await ExpectFilterValuesAsync(page, "Standard", pool: true, "1");

        // Signing in comes back to the very same address and filters.
        await GuestSite.SignInAsync(page, account);
        await Expect(page).ToHaveURLAsync(filtered);
        await Expect(RoomHeading(page, "Cactus Single")).ToBeVisibleAsync();
        await ExpectFilterValuesAsync(page, "Standard", pool: true, "1");
        await Expect(page.GetByRole(AriaRole.Link, new() { NameRegex = new Regex(@"View room\s*: Cactus Single") })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task AM_03_every_selected_amenity_has_to_be_present_and_clear_filters_brings_the_rooms_back()
    {
        var page = await GuestPageAsync();
        await OpenResultsAsync(page);
        Assert.SkipWhen(await RoomHeading(page, "Cactus Single").CountAsync() == 0, DemoMissing);
        await OpenFiltersAsync(page);
        var form = Filters(page);

        await form.GetByLabel("Air conditioning").CheckAsync();
        await form.GetByLabel("Balcony").CheckAsync();
        await form.GetByRole(AriaRole.Button, new() { Name = "Show rooms" }).ClickAsync();

        // Only the suite has both. Dates stay in the address.
        await Expect(RoomHeading(page, "Harbour Suite")).ToBeVisibleAsync();
        await Expect(RoomHeading(page, "Cactus Single")).ToHaveCountAsync(0);
        await Expect(RoomHeading(page, "Dune Deluxe")).ToHaveCountAsync(0);
        await Expect(page).ToHaveURLAsync(new Regex(@"checkIn=\d{4}-\d{2}-\d{2}&checkOut=\d{4}-\d{2}-\d{2}"));
        var filtered = page.Url;

        await OpenFiltersAsync(page);
        await form.GetByRole(AriaRole.Button, new() { Name = "Clear filters" }).ClickAsync();

        await Expect(RoomHeading(page, "Cactus Single")).ToBeVisibleAsync();
        await Expect(page).Not.ToHaveURLAsync(new Regex("amenityIds"));
        await Expect(page).ToHaveURLAsync(new Regex(@"checkIn=\d{4}-\d{2}-\d{2}"));
        Assert.NotEqual(filtered, page.Url);
    }

    [Fact]
    public async Task S4_01_guests_and_maximum_rate_narrow_the_list_and_the_limit_itself_is_allowed()
    {
        var page = await GuestPageAsync();
        await OpenResultsAsync(page);
        Assert.SkipWhen(await RoomHeading(page, "Cactus Single").CountAsync() == 0, DemoMissing);
        await OpenFiltersAsync(page);
        var form = Filters(page);

        await SearchForGuestsAsync(page, "2");
        await Expect(page).ToHaveURLAsync(new Regex("guests=2"));
        await OpenFiltersAsync(page);
        await form.GetByLabel("Max rate a night, before tax (USD)").FillAsync("120");
        await form.GetByRole(AriaRole.Button, new() { Name = "Show rooms" }).ClickAsync();

        // Cactus Single holds 1 guest; Dune Deluxe costs 180; Garden Double is 2 guests at exactly 120.
        await Expect(RoomHeading(page, "Garden Double")).ToBeVisibleAsync();
        await Expect(RoomHeading(page, "Cactus Single")).ToHaveCountAsync(0);
        await Expect(RoomHeading(page, "Dune Deluxe")).ToHaveCountAsync(0);
        await Expect(page).ToHaveURLAsync(new Regex(@"guests=2&.*maxRate=120|maxRate=120&.*guests=2"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("two")]
    public async Task S4_02_a_guest_count_that_is_not_a_positive_whole_number_is_refused_with_a_message_and_no_search(
        string value)
    {
        var page = await GuestPageAsync();
        await OpenResultsAsync(page);
        var before = page.Url;
        var searched = false;
        page.Request += (_, request) => searched |= request.Url.Contains("/api/rooms?", StringComparison.Ordinal);

        var form = Search(page);
        // A number field refuses letters by itself, so the text goes in as a value and the form checks it.
        await form.GetByLabel("Guests").EvaluateAsync("(e, v) => { e.type = 'text'; }");
        await SearchForGuestsAsync(page, value);

        await Expect(form.GetByText(new Regex("whole number|above 0|1 or more|at least", RegexOptions.IgnoreCase)).First).ToBeVisibleAsync();
        Assert.Equal(before, page.Url);
        Assert.False(searched);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("cheap")]
    public async Task S4_02_a_maximum_rate_that_is_not_a_positive_amount_is_refused_with_a_message(string value)
    {
        var page = await GuestPageAsync();
        await OpenResultsAsync(page);
        await OpenFiltersAsync(page);
        var before = page.Url;
        var form = Filters(page);

        await form.GetByLabel("Max rate a night, before tax (USD)").FillAsync(value);
        await form.GetByRole(AriaRole.Button, new() { Name = "Show rooms" }).ClickAsync();

        await Expect(form.Locator(".field-error")).ToBeVisibleAsync();
        Assert.Equal(before, page.Url);
        await Expect(page.GetByRole(AriaRole.Link, new() { NameRegex = ViewRoom() }).First).ToBeVisibleAsync();
    }

    [Fact]
    public async Task S4_02_no_match_offers_to_clear_the_filters()
    {
        var page = await GuestPageAsync();
        await OpenResultsAsync(page);
        await OpenFiltersAsync(page);
        var form = Filters(page);

        await form.GetByLabel("Max rate a night, before tax (USD)").FillAsync("1");
        await form.GetByRole(AriaRole.Button, new() { Name = "Show rooms" }).ClickAsync();

        await Expect(RoomHeading(page, "No rooms match your filters.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { NameRegex = ViewRoom() })).ToHaveCountAsync(0);
        await AdminSite.ShotAsync(page, "guest-results-empty");
        await page.Locator(".results").GetByRole(AriaRole.Button, new() { Name = "Clear filters" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { NameRegex = ViewRoom() }).First).ToBeVisibleAsync();
        await Expect(page).Not.ToHaveURLAsync(new Regex("maxRate"));
        await Expect(page).ToHaveURLAsync(new Regex("guests=1"));
    }

    [Theory]
    [InlineData("guests=abc")]
    [InlineData("maxRate=-5")]
    [InlineData("typeId=x")]
    [InlineData("amenityIds=y")]
    [InlineData("page=0")]
    [InlineData("checkIn=2031-05-03&checkOut=2031-05-01")]
    public async Task S4_02_an_address_with_a_bad_value_shows_what_is_wrong_and_no_rooms(string query)
    {
        var page = await GuestPageAsync();

        await page.GotoAsync("/hotel/rooms?" + query);

        var banner = page.GetByRole(AriaRole.Alert).Filter(new() { HasText = "Check your search" });
        await Expect(banner).ToBeVisibleAsync();
        await Expect(banner.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
        await Expect(page.GetByRole(AriaRole.Link, new() { NameRegex = ViewRoom() })).ToHaveCountAsync(0);
        await AdminSite.ShotAsync(page, "guest-results-bad-address");
        // The reader can still fix it: the filters are on the page.
        await OpenFiltersAsync(page);
    }

    [Fact]
    public async Task M5_14_every_photo_of_the_results_loads_and_none_falls_back_to_the_placeholder()
    {
        var page = await GuestPageAsync();
        await OpenResultsAsync(page);
        Assert.SkipWhen(await RoomHeading(page, "Cactus Single").CountAsync() == 0, DemoMissing);

        await page.WaitForFunctionAsync("""
            () => {
              const images = [...document.querySelectorAll('.room-row img')];
              return images.length >= 4 && images.every(i => i.complete && i.naturalWidth > 0);
            }
            """);

        await Expect(page.Locator(".room-row .no-photo")).ToHaveCountAsync(0);
        // The pictures come from the API, as absolute addresses, and not from the guest site itself.
        var sources = await page.Locator(".room-row img").EvaluateAllAsync<string[]>("els => els.map(e => e.src)");
        Assert.All(sources, s => Assert.Matches(@"^https?://[^/]+/images/[^/]+\.(png|jpe?g)$", s));
        await AdminSite.ShotAsync(page, "guest-results");
    }

    [Fact]
    public async Task AM_02_the_room_page_shows_its_gallery_and_every_photo_loads()
    {
        var account = GuestSite.RequireGuest();
        var page = await GuestPageAsync();
        await page.GotoAsync("/");
        await GuestSite.SignInAsync(page, account);
        await OpenResultsAsync(page);
        Assert.SkipWhen(await RoomHeading(page, "Harbour Suite").CountAsync() == 0, DemoMissing);

        await page.GetByRole(AriaRole.Link, new() { NameRegex = new Regex(@"View room\s*: Harbour Suite") }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Harbour Suite");
        var gallery = page.Locator(".gallery");
        await Expect(gallery.GetByText("1 of 2")).ToBeVisibleAsync();
        await page.WaitForFunctionAsync("""
            () => [...document.querySelectorAll('.gallery img')].length >= 3
              && [...document.querySelectorAll('.gallery img')].every(i => i.complete && i.naturalWidth > 0)
            """);
        var first = await gallery.Locator(".arch img").GetAttributeAsync("src");

        await gallery.GetByRole(AriaRole.Button, new() { Name = "Next photo" }).ClickAsync();
        await Expect(gallery.GetByText("2 of 2")).ToBeVisibleAsync();
        var second = await gallery.Locator(".arch img").GetAttributeAsync("src");
        Assert.NotEqual(first, second);

        // Keyboard: arrows move too, and thumbnails jump.
        await gallery.GetByRole(AriaRole.Button, new() { Name = "Next photo" }).FocusAsync();
        await page.Keyboard.PressAsync("ArrowRight");
        await Expect(gallery.GetByText("1 of 2")).ToBeVisibleAsync();
        await gallery.GetByRole(AriaRole.Button, new() { Name = "Show photo 2 of 2" }).ClickAsync();
        await Expect(gallery.GetByText("2 of 2")).ToBeVisibleAsync();
        await AdminSite.ShotAsync(page, "guest-room");

        // The amenities and details of the room are on the page.
        await Expect(page.GetByText("Balcony").First).ToBeVisibleAsync();
        await Expect(page.GetByText("Harbour Lights Hotel").First).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData(1280, 800)]
    [InlineData(360, 740)]
    public async Task Accessibility_the_results_with_filters_open_have_no_axe_violation(int width, int height)
    {
        var page = await GuestPageAsync();
        await page.SetViewportSizeAsync(width, height);
        await OpenResultsAsync(page, "?guests=1");
        await OpenFiltersAsync(page);
        await AdminSite.ShotAsync(page, "guest-results-filters-open");

        await AdminSite.AssertNoAxeViolationsAsync(page);
        await AssertNoHorizontalScrollAsync(page);
    }

    [Theory]
    [InlineData(1280, 800)]
    [InlineData(360, 740)]
    public async Task Accessibility_the_results_with_no_match_have_no_axe_violation(int width, int height)
    {
        var page = await GuestPageAsync();
        await page.SetViewportSizeAsync(width, height);
        await page.GotoAsync("/hotel/rooms?guests=1&maxRate=1");
        await Expect(RoomHeading(page, "No rooms match your filters.")).ToBeVisibleAsync();

        await AdminSite.AssertNoAxeViolationsAsync(page);
        await AssertNoHorizontalScrollAsync(page);
    }

    [Theory]
    [InlineData(1280, 800)]
    [InlineData(360, 740)]
    public async Task Accessibility_the_room_page_with_its_gallery_has_no_axe_violation(int width, int height)
    {
        var account = GuestSite.RequireGuest();
        var page = await GuestPageAsync();
        await page.GotoAsync("/");
        await GuestSite.SignInAsync(page, account);
        await page.SetViewportSizeAsync(width, height);
        await OpenResultsAsync(page);
        Assert.SkipWhen(await RoomHeading(page, "Harbour Suite").CountAsync() == 0, DemoMissing);
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new Regex(@"View room\s*: Harbour Suite") }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Harbour Suite");
        await Expect(page.Locator(".gallery").GetByText("1 of 2")).ToBeVisibleAsync();
        await AdminSite.ShotAsync(page, "guest-room-a11y");

        await AdminSite.AssertNoAxeViolationsAsync(page);
        await AssertNoHorizontalScrollAsync(page);
    }

    private static async Task AssertNoHorizontalScrollAsync(IPage page) =>
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth"),
            "The page scrolls sideways.");

    [GeneratedRegex(@"/hotel/rooms\?.*typeId=\d+.*amenityIds=\d+")]
    private static partial Regex FilteredAddress();

    [GeneratedRegex(@"^\d+ rooms? listed$")]
    private static partial Regex RoomsListed();

    [GeneratedRegex("^Filters")]
    private static partial Regex FiltersButton();

    [GeneratedRegex("View room|Sign in to view and book")]
    private static partial Regex ViewRoom();
}
