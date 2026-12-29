using System.Text.RegularExpressions;
using HotelManagementSystem.EndToEndTests.Infrastructure;
using Microsoft.Playwright;
using static HotelManagementSystem.EndToEndTests.Infrastructure.AdminSite;
using static Microsoft.Playwright.Assertions;

namespace HotelManagementSystem.EndToEndTests;

/// <summary>
/// AC-M5-09 to AC-M5-15, AC-HT-01, AC-HT-02, AC-HT-04, AC-AM-01, AC-ID-04: the admin pages for rooms, hotels, room
/// types and amenities, in a real browser. Every test makes its own uniquely named data and takes it away again.
/// Rooms go to the demo hotel and are deleted at the end; a hotel cannot be deleted, so the hotel tests leave an
/// inactive one behind (nothing offers to remove a hotel).
/// </summary>
public sealed class CatalogueAdminJourneys(BrowserFixture browser) : BrowserTest(browser)
{
    private const string DemoHotel = "Harbour Lights Hotel";

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 9)];

    private static byte[] Red => Png(200, 40, 40);
    private static byte[] Blue => Png(40, 60, 200);
    private static byte[] Green => Png(40, 160, 60);

    private static FilePayload File(string name, byte[] bytes, string type = "image/png") =>
        new() { Name = name, MimeType = type, Buffer = bytes };

    private async Task<IPage> SignedInAdminAsync()
    {
        var account = RequireAdmin();
        var page = await AdminPageAsync();
        await SignInAsync(page, account);
        return page;
    }

    /// <summary>A page of the guest site in the same browser, for what a guest would see.</summary>
    private static async Task<IPage> GuestViewAsync(IPage admin)
    {
        var guest = await admin.Context.NewPageAsync();
        await guest.SetViewportSizeAsync(1280, 900);
        return guest;
    }

    private static async Task ExpectGuestSeesAsync(IPage guest, string room, bool visible)
    {
        await guest.GotoAsync(E2ESettings.GuestUrl + "/hotel/rooms");
        await Expect(guest.GetByRole(AriaRole.Link, new() { NameRegex = new("View room|Sign in to view and book") }).First).ToBeVisibleAsync();
        await Expect(guest.GetByRole(AriaRole.Heading, new() { Name = room, Exact = true })).ToHaveCountAsync(visible ? 1 : 0);
    }

    private static async Task FillRoomAsync(IPage page, string name, string rate = "99.50", string guests = "2",
        string size = "180", string details = "A room made by a browser test.", string hotel = DemoHotel, string type = "Standard")
    {
        await page.GetByLabel("Hotel", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = hotel });
        await page.GetByLabel("Name", new() { Exact = true }).FillAsync(name);
        await page.GetByLabel("Type", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = type });
        await page.GetByLabel("Guests", new() { Exact = true }).FillAsync(guests);
        await page.GetByLabel("Nightly rate (USD)").FillAsync(rate);
        await page.GetByLabel("Size (sq ft)").FillAsync(size);
        await page.GetByLabel("Details", new() { Exact = true }).FillAsync(details);
    }

    private static async Task AddPhotosAsync(IPage page, params FilePayload[] files)
    {
        var before = await page.Locator(".photo-list img.photo-image").CountAsync();
        await page.GetByLabel("Add photos").SetInputFilesAsync(files);
        await Expect(page.Locator(".photo-list img.photo-image")).ToHaveCountAsync(before + files.Length);
        // Every uploaded tile shows a real picture.
        await page.WaitForFunctionAsync("() => [...document.querySelectorAll('.photo-image')].every(i => i.complete && i.naturalWidth > 0)");
        await Expect(page.GetByText("Waiting for uploads")).ToHaveCountAsync(0);
    }

    private static async Task SaveRoomAsync(IPage page) =>
        await page.GetByRole(AriaRole.Button, new() { Name = "Save room" }).ClickAsync();

    private static async Task CreateRoomAsync(IPage page, string name, params FilePayload[] photos)
    {
        await GotoAsync(page, "/hotel-room/create");
        await Expect(Heading(page, "New room")).ToBeVisibleAsync();
        await FillRoomAsync(page, name);
        await AddPhotosAsync(page, photos);
        await SaveRoomAsync(page);
        await Expect(Heading(page, "Rooms")).ToBeVisibleAsync();
        await Expect(Row(page, name)).ToBeVisibleAsync();
    }

    /// <summary>Best effort: a failed test must not leave its room on the guest site.</summary>
    private static async Task RemoveRoomAsync(IPage page, string name)
    {
        try
        {
            await GotoAsync(page, "/hotel-rooms");
            var row = Row(page, name);
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Rooms", Exact = true })).ToBeVisibleAsync();
            // The text filter ignores case, so same-named rooms of two hotels may both match: take them one by one.
            while (await row.CountAsync() > 0)
            {
                var before = await row.CountAsync();
                await row.First.GetByRole(AriaRole.Button, new() { NameRegex = new("^Delete") }).ClickAsync();
                await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Delete room" }).ClickAsync();
                await Expect(row).ToHaveCountAsync(before - 1);
            }
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException or TaskCanceledException)
        {
            Console.Error.WriteLine($"Could not remove the test room '{name}': {exception.Message}");
        }
    }

    // ------------------------------------------------------------------ rooms

    [Fact]
    public async Task M5_09_a_room_is_created_with_a_photo_shows_on_the_guest_site_is_edited_deactivated_and_deleted()
    {
        var page = await SignedInAdminAsync();
        var guest = await GuestViewAsync(page);
        var name = Unique("E2E Room");
        var renamed = name + " edited";
        try
        {
            // Create. The list shows it as Active, with its photo.
            await CreateRoomAsync(page, name, File("red.png", Red));
            var row = Row(page, name);
            await Expect(row).ToContainTextAsync(DemoHotel);
            await Expect(row).ToContainTextAsync("Standard");
            await Expect(row).ToContainTextAsync("99.50 USD");
            await Expect(row.GetByText("Active", new() { Exact = true })).ToBeVisibleAsync();
            await Expect(page.GetByText($"{name} was saved.")).ToBeVisibleAsync();
            await ShotAsync(page, "admin-rooms-after-create");
            await page.WaitForFunctionAsync("() => [...document.querySelectorAll('.data-table img')].every(i => i.complete && i.naturalWidth > 0)");

            // The guest site lists it with the price and a photo that loads (M5-09, M5-14).
            await ExpectGuestSeesAsync(guest, name, true);
            var card = guest.GetByRole(AriaRole.Listitem).Filter(new() { Has = guest.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true }) });
            await Expect(card).ToContainTextAsync("99.50 USD a night");
            await Expect(card.Locator("img")).ToHaveCountAsync(1);
            await guest.WaitForFunctionAsync("n => { const i = [...document.querySelectorAll('.room-row')].find(r => r.textContent.includes(n))?.querySelector('img'); return !!i && i.complete && i.naturalWidth > 0; }", name);

            // Edit: the form is filled with what was saved; a change reaches the guest site.
            await row.GetByRole(AriaRole.Link, new() { NameRegex = new("^Edit") }).ClickAsync();
            await Expect(Heading(page, "Edit " + name)).ToBeVisibleAsync();
            await Expect(page.GetByLabel("Name", new() { Exact = true })).ToHaveValueAsync(name);
            await Expect(page.GetByLabel("Nightly rate (USD)")).ToHaveValueAsync(new Regex(@"^99\.50?$"));
            await Expect(page.GetByLabel("Hotel", new() { Exact = true })).ToHaveValueAsync(new Regex(@"^\d+$"));
            await Expect(page.Locator(".photo-list img.photo-image")).ToHaveCountAsync(1);
            await page.GetByLabel("Name", new() { Exact = true }).FillAsync(renamed);
            await page.GetByLabel("Nightly rate (USD)").FillAsync("120.25");
            await SaveRoomAsync(page);
            await Expect(Row(page, renamed)).ToContainTextAsync("120.25 USD");
            await ExpectGuestSeesAsync(guest, renamed, true);
            await ExpectGuestSeesAsync(guest, name, false);

            // Deactivate: asks first; Keep room changes nothing; then it is gone from the guest site but stays in the list.
            row = Row(page, renamed);
            await row.GetByRole(AriaRole.Button, new() { NameRegex = new("^Deactivate") }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog);
            await Expect(dialog.GetByRole(AriaRole.Heading, new() { Name = $"Deactivate {renamed}?" })).ToBeVisibleAsync();
            await Expect(dialog).ToContainTextAsync("Guests won't see it. Existing bookings stay.");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Keep room" }).ClickAsync();
            await Expect(dialog).ToBeHiddenAsync();
            await Expect(row.GetByText("Active", new() { Exact = true })).ToBeVisibleAsync();
            await row.GetByRole(AriaRole.Button, new() { NameRegex = new("^Deactivate") }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Deactivate room" }).ClickAsync();
            await Expect(row.GetByText("Inactive", new() { Exact = true })).ToBeVisibleAsync();
            await Expect(page.GetByText($"{renamed} was deactivated.")).ToBeVisibleAsync();
            await ExpectGuestSeesAsync(guest, renamed, false);

            // Reactivate needs no dialog and brings it back (M5-13).
            await row.GetByRole(AriaRole.Button, new() { NameRegex = new("^Activate") }).ClickAsync();
            await Expect(row.GetByText("Active", new() { Exact = true })).ToBeVisibleAsync();
            await ExpectGuestSeesAsync(guest, renamed, true);

            // Delete: cancelling changes nothing; confirming removes it from the list and the guest site (M5-12).
            await row.GetByRole(AriaRole.Button, new() { NameRegex = new("^Delete") }).ClickAsync();
            await Expect(dialog.GetByRole(AriaRole.Heading, new() { Name = $"Delete {renamed}?" })).ToBeVisibleAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Keep room" }).ClickAsync();
            await Expect(row).ToBeVisibleAsync();
            await row.GetByRole(AriaRole.Button, new() { NameRegex = new("^Delete") }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Delete room" }).ClickAsync();
            await Expect(Row(page, renamed)).ToHaveCountAsync(0);
            await Expect(page.GetByText($"{renamed} was deleted.")).ToBeVisibleAsync();
            await ExpectGuestSeesAsync(guest, renamed, false);
        }
        finally
        {
            await RemoveRoomAsync(page, renamed);
            await RemoveRoomAsync(page, name);
        }
    }

    [Fact]
    public async Task M5_15_photos_are_reordered_and_removed_and_abandoned_changes_keep_them()
    {
        var page = await SignedInAdminAsync();
        var guest = await GuestViewAsync(page);
        var name = Unique("E2E Photos");
        try
        {
            await CreateRoomAsync(page, name, File("red.png", Red), File("blue.png", Blue), File("green.png", Green));
            await Row(page, name).GetByRole(AriaRole.Link, new() { NameRegex = new("^Edit") }).ClickAsync();
            await Expect(Heading(page, "Edit " + name)).ToBeVisibleAsync();
            var tiles = page.Locator(".photo-list > li");
            await Expect(tiles).ToHaveCountAsync(3);
            var first = await Photo(page, 0);

            // Move the first photo later; the list order changes at once, the order on the guest site only on save.
            await tiles.Nth(0).GetByRole(AriaRole.Button, new() { NameRegex = new("^Later") }).ClickAsync();
            await Expect(tiles.Nth(1).Locator("img.photo-image")).ToHaveAttributeAsync("src", first!);
            Assert.NotEqual(first, await Photo(page, 0));
            await Expect(tiles.Nth(0).GetByRole(AriaRole.Button, new() { NameRegex = new("^Earlier") })).ToBeDisabledAsync();

            // Remove is staged: the tile dims and can be undone.
            await tiles.Nth(2).GetByRole(AriaRole.Button, new() { NameRegex = new("^Remove") }).ClickAsync();
            await Expect(tiles.Nth(2)).ToContainTextAsync("Removed when you save");
            await tiles.Nth(2).GetByRole(AriaRole.Button, new() { NameRegex = new("^Undo") }).ClickAsync();
            await Expect(tiles.Nth(2)).Not.ToContainTextAsync("Removed when you save");
            await tiles.Nth(2).GetByRole(AriaRole.Button, new() { NameRegex = new("^Remove") }).ClickAsync();
            await ShotAsync(page, "admin-room-form-photos");

            // Abandon: nothing was saved (M5-15), the room still has three photos in the old order.
            await page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
            await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Discard changes" }).ClickAsync();
            await Expect(Heading(page, "Rooms")).ToBeVisibleAsync();
            await Row(page, name).GetByRole(AriaRole.Link, new() { NameRegex = new("^Edit") }).ClickAsync();
            await Expect(tiles).ToHaveCountAsync(3);
            Assert.Equal(first, await Photo(page, 0));

            // Do it again and save: two photos, the first one moved.
            await tiles.Nth(0).GetByRole(AriaRole.Button, new() { NameRegex = new("^Later") }).ClickAsync();
            await Expect(tiles.Nth(1).Locator("img.photo-image")).ToHaveAttributeAsync("src", first!);
            var order = new[] { await Photo(page, 0), await Photo(page, 1) };
            var removed = await Photo(page, 2);
            Assert.Equal(200, (await page.APIRequest.GetAsync(removed!)).Status);
            await tiles.Nth(2).GetByRole(AriaRole.Button, new() { NameRegex = new("^Remove") }).ClickAsync();
            await SaveRoomAsync(page);
            await Expect(Heading(page, "Rooms")).ToBeVisibleAsync();
            await Row(page, name).GetByRole(AriaRole.Link, new() { NameRegex = new("^Edit") }).ClickAsync();
            await Expect(tiles).ToHaveCountAsync(2);
            Assert.Equal(order, new[] { await Photo(page, 0), await Photo(page, 1) });

            // The guest site shows the new first photo, and the removed file is no longer served.
            await guest.GotoAsync(E2ESettings.GuestUrl + "/hotel/rooms");
            var listed = guest.GetByRole(AriaRole.Listitem).Filter(new() { Has = guest.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true }) });
            await Expect(listed.Locator("img")).ToHaveAttributeAsync("src", order[0]!);
            Assert.Equal(404, (await guest.APIRequest.GetAsync(removed!)).Status);
        }
        finally
        {
            await RemoveRoomAsync(page, name);
        }

        static async Task<string?> Photo(IPage page, int index) =>
            await page.Locator(".photo-list > li img.photo-image").Nth(index).GetAttributeAsync("src");
    }

    [Fact]
    public async Task M5_10_a_room_is_refused_with_a_message_for_each_field_and_nothing_is_saved()
    {
        var page = await SignedInAdminAsync();
        await GotoAsync(page, "/hotel-room/create");
        await Expect(Heading(page, "New room")).ToBeVisibleAsync();
        await ShotAsync(page, "admin-room-form-empty");

        await SaveRoomAsync(page);

        var summary = ErrorSummary(page);
        await Expect(summary).ToBeVisibleAsync();
        await Expect(summary).ToBeFocusedAsync();
        foreach (var message in new[] { "Choose a hotel.", "Enter the room name.", "Choose a room type.", "Occupancy must be above 0.",
                     "The rate must be above 0.", "The size must be above 0.", "Enter the room details.", "Add at least one photo." })
            await Expect(summary).ToContainTextAsync(message);
        // The same messages stand at their fields, and the summary links lead there.
        await Expect(page.Locator("#room-name-error")).ToHaveTextAsync("Enter the room name.");
        await summary.GetByRole(AriaRole.Link, new() { Name = "Enter the room name." }).ClickAsync();
        await Expect(page.GetByLabel("Name", new() { Exact = true })).ToBeFocusedAsync();
        await Expect(page.GetByLabel("Name", new() { Exact = true })).ToHaveAttributeAsync("aria-invalid", "true");
        await ShotAsync(page, "admin-room-form-errors");
        await AssertNoAxeViolationsAsync(page);

        // Bad numbers one by one.
        await FillRoomAsync(page, "QA never saved", rate: "10.999", guests: "0", size: "-4");
        await SaveRoomAsync(page);
        await Expect(page.Locator("#room-rate-error")).ToHaveTextAsync("The rate can have at most 2 decimals.");
        await Expect(page.Locator("#room-guests-error")).ToHaveTextAsync("Occupancy must be above 0.");
        await Expect(page.Locator("#room-size-error")).ToHaveTextAsync("The size must be above 0.");

        // Nothing reached the list.
        await GotoAsync(page, "/hotel-rooms");
        await Expect(Heading(page, "Rooms")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Main)).Not.ToContainTextAsync("QA never saved");
    }

    [Fact]
    public async Task M5_14_a_photo_that_is_not_a_jpg_or_png_is_rejected_with_the_reason_and_the_others_continue()
    {
        var page = await SignedInAdminAsync();
        await GotoAsync(page, "/hotel-room/create");
        await Expect(Heading(page, "New room")).ToBeVisibleAsync();

        await page.GetByLabel("Add photos").SetInputFilesAsync(
        [
            File("menu.pdf", "%PDF-1.4"u8.ToArray(), "application/pdf"),
            File("photo.png", "this is not a picture"u8.ToArray()),
            File("empty.png", []),
            File("fine.png", Red),
        ]);

        var rejected = page.GetByRole(AriaRole.Alert).Or(page.GetByRole(AriaRole.Status)).Filter(new() { HasText = "Some photos were not added" });
        await Expect(page.GetByText("Some photos were not added")).ToBeVisibleAsync();
        await Expect(page.Locator(".banner li").GetByText("menu.pdf: use a JPG or PNG.")).ToBeVisibleAsync();
        await Expect(page.Locator(".banner li").GetByText("photo.png isn't a valid image.")).ToBeVisibleAsync();
        await Expect(page.Locator(".photo-list img.photo-image")).ToHaveCountAsync(1);
        await Expect(page.GetByText("Waiting for uploads")).ToHaveCountAsync(0);
        await ShotAsync(page, "admin-room-form-rejected");
        GC.KeepAlive(rejected);
    }

    [Fact]
    public async Task M5_14_a_photo_over_five_megabytes_is_rejected_with_the_reason()
    {
        var page = await SignedInAdminAsync();
        await GotoAsync(page, "/hotel-room/create");
        await Expect(Heading(page, "New room")).ToBeVisibleAsync();
        var big = new byte[5 * 1024 * 1024 + 1024];
        Red.CopyTo(big, 0);

        await page.GetByLabel("Add photos").SetInputFilesAsync(File("big.png", big));

        await Expect(page.Locator(".banner li").GetByText("big.png is over 5 MB.")).ToBeVisibleAsync();
        await Expect(page.Locator(".photo-list img.photo-image")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task M5_10_a_second_room_with_the_same_name_in_a_hotel_is_refused_ignoring_case_and_outer_spaces()
    {
        var page = await SignedInAdminAsync();
        var name = Unique("E2E Twin");
        try
        {
            await CreateRoomAsync(page, name, File("red.png", Red));

            await GotoAsync(page, "/hotel-room/create");
            await Expect(Heading(page, "New room")).ToBeVisibleAsync();
            await FillRoomAsync(page, "  " + name.ToUpperInvariant() + "  ");
            await AddPhotosAsync(page, File("blue.png", Blue));
            await SaveRoomAsync(page);

            await Expect(page.Locator("#room-name-error")).ToHaveTextAsync("A room with this name already exists in this hotel.");
            await Expect(ErrorSummary(page)).ToBeVisibleAsync();
            await ShotAsync(page, "admin-room-form-duplicate");
            // Still on the form, nothing was added.
            await Expect(Heading(page, "New room")).ToBeVisibleAsync();

            // In another hotel the same name is fine (names are unique within a hotel only, HT-04).
            await page.GetByLabel("Hotel", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Desert Rose Resort" });
            await SaveRoomAsync(page);
            await Expect(Heading(page, "Rooms")).ToBeVisibleAsync();
            await Expect(Row(page, name).Filter(new() { HasText = "Desert Rose Resort" })).ToHaveCountAsync(1);
            await Expect(Row(page, name).Filter(new() { HasText = DemoHotel })).ToHaveCountAsync(1);
        }
        finally
        {
            await RemoveRoomAsync(page, name.ToUpperInvariant());
            await RemoveRoomAsync(page, name);
        }
    }

    [Fact]
    public async Task M5_11_changes_to_a_form_are_guarded_leaving_asks_and_keep_editing_stays()
    {
        var page = await SignedInAdminAsync();
        await GotoAsync(page, "/hotel-rooms");
        await Expect(Row(page, "Garden Double")).ToBeVisibleAsync();
        await Row(page, "Garden Double").GetByRole(AriaRole.Link, new() { NameRegex = new("^Edit") }).ClickAsync();
        await Expect(Heading(page, "Edit Garden Double")).ToBeVisibleAsync();
        var nameField = page.GetByLabel("Name", new() { Exact = true });

        // Untouched: Cancel leaves without asking.
        await page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
        await Expect(Heading(page, "Rooms")).ToBeVisibleAsync();

        // Touched: Cancel asks; Keep editing stays with the typed text.
        await Row(page, "Garden Double").GetByRole(AriaRole.Link, new() { NameRegex = new("^Edit") }).ClickAsync();
        await nameField.FillAsync("Garden Double (never saved)");
        await page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await Expect(dialog.GetByRole(AriaRole.Heading, new() { Name = "Discard changes?" })).ToBeVisibleAsync();
        await ShotAsync(page, "admin-room-form-discard");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Keep editing" }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();
        await Expect(nameField).ToHaveValueAsync("Garden Double (never saved)");

        // A link inside the site asks too.
        await page.GetByRole(AriaRole.Link, new() { Name = "Back to rooms" }).ClickAsync();
        await Expect(dialog.GetByRole(AriaRole.Heading, new() { Name = "Discard changes?" })).ToBeVisibleAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Discard changes" }).ClickAsync();
        await Expect(Heading(page, "Rooms")).ToBeVisibleAsync();

        // Nothing changed.
        await Expect(Row(page, "Garden Double")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Main)).Not.ToContainTextAsync("never saved");
    }

    // ------------------------------------------------------------------ hotels

    [Fact]
    public async Task HT_01_a_hotel_is_created_refused_when_wrong_listed_and_deactivated_after_confirmation()
    {
        var page = await SignedInAdminAsync();
        var name = Unique("E2E Hotel");
        await GotoAsync(page, "/hotels");
        await Expect(Heading(page, "Hotels")).ToBeVisibleAsync();
        await Expect(Row(page, DemoHotel)).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "New hotel" }).First.ClickAsync();
        await Expect(Heading(page, "New hotel")).ToBeVisibleAsync();
        // Defaults of the form: tax 0, window 2 days, active.
        await Expect(page.GetByLabel("Tax %")).ToHaveValueAsync("0");
        await Expect(page.GetByLabel("Cancellation window (days)")).ToHaveValueAsync("2");
        await Expect(page.GetByLabel("Active. Guests can see its rooms.")).ToBeCheckedAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Save hotel" }).ClickAsync();
        await Expect(ErrorSummary(page)).ToContainTextAsync("Enter the hotel name.");
        await Expect(ErrorSummary(page)).ToContainTextAsync("Enter the address.");
        await Expect(ErrorSummary(page)).ToContainTextAsync("Choose a time zone from the list.");
        await page.GetByLabel("Name", new() { Exact = true }).FillAsync(name);
        await page.GetByLabel("Tax %").FillAsync("101");
        await page.GetByLabel("Cancellation window (days)").FillAsync("366");
        await page.GetByLabel("Time zone").SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await page.GetByRole(AriaRole.Button, new() { Name = "Save hotel" }).ClickAsync();
        await Expect(page.Locator("#hotel-tax-error")).ToHaveTextAsync("The tax must be between 0 and 100.");
        await Expect(page.Locator("#hotel-window-error")).ToHaveTextAsync("The cancellation window must be between 0 and 365 days.");
        await ShotAsync(page, "admin-hotel-form-errors");

        await page.GetByLabel("Tax %").FillAsync("12.5");
        await page.GetByLabel("Cancellation window (days)").FillAsync("3");
        await page.GetByLabel("Address").FillAsync("9 Test Street");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save hotel" }).ClickAsync();

        await Expect(Heading(page, "Hotels")).ToBeVisibleAsync();
        var row = Row(page, name);
        await Expect(row).ToContainTextAsync("9 Test Street");
        await Expect(row).ToContainTextAsync("12.5");
        await Expect(row.GetByText("Active", new() { Exact = true })).ToBeVisibleAsync();

        // It is offered to guests as a search option (HT-02).
        var guest = await GuestViewAsync(page);
        await guest.GotoAsync(E2ESettings.GuestUrl + "/hotel/rooms");
        await Expect(guest.GetByRole(AriaRole.Search, new() { Name = "Find a room" }).GetByLabel("Hotel").Locator("option", new() { HasText = name })).ToHaveCountAsync(1);

        // A second hotel with the same name is refused.
        await page.GetByRole(AriaRole.Link, new() { Name = "New hotel" }).First.ClickAsync();
        await page.GetByLabel("Name", new() { Exact = true }).FillAsync(name.ToLowerInvariant());
        await page.GetByLabel("Address").FillAsync("Another address");
        await page.GetByLabel("Time zone").SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await page.GetByRole(AriaRole.Button, new() { Name = "Save hotel" }).ClickAsync();
        await Expect(page.Locator("#hotel-name-error")).ToHaveTextAsync("A hotel with this name already exists.");

        // Deactivate: unticking Active asks first.
        await GotoAsync(page, "/hotels");
        await Row(page, name).GetByRole(AriaRole.Link, new() { NameRegex = new("^Edit") }).ClickAsync();
        await Expect(Heading(page, "Edit " + name)).ToBeVisibleAsync();
        await page.GetByLabel("Active. Guests can see its rooms.").UncheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Save hotel" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await Expect(dialog.GetByRole(AriaRole.Heading, new() { Name = $"Deactivate {name}?" })).ToBeVisibleAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Keep hotel active" }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Save hotel" }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Deactivate hotel" }).ClickAsync();

        await Expect(Heading(page, "Hotels")).ToBeVisibleAsync();
        await Expect(Row(page, name).GetByText("Inactive", new() { Exact = true })).ToBeVisibleAsync();
        await guest.GotoAsync(E2ESettings.GuestUrl + "/hotel/rooms");
        await Expect(guest.GetByRole(AriaRole.Search, new() { Name = "Find a room" }).GetByLabel("Hotel").Locator("option", new() { HasText = "Any" })).ToHaveCountAsync(1);
        await Expect(guest.GetByRole(AriaRole.Search, new() { Name = "Find a room" }).GetByLabel("Hotel").Locator("option", new() { HasText = name })).ToHaveCountAsync(0);
    }

    // ------------------------------------------------------------------ types and amenities

    private static ILocator Panel(IPage page, string heading) =>
        page.GetByRole(AriaRole.Region, new() { Name = heading });

    [Theory]
    [InlineData("Amenities", "amenity", "Add amenity")]
    [InlineData("Room types", "room type", "Add type")]
    public async Task AM_01_an_entry_is_added_renamed_and_deleted_and_blank_or_repeated_names_are_refused(
        string heading, string singular, string addLabel)
    {
        var page = await SignedInAdminAsync();
        var name = Unique("E2E Entry");
        var renamed = name + " v2";
        await GotoAsync(page, "/types-and-amenities");
        await Expect(Heading(page, "Types and amenities")).ToBeVisibleAsync();
        var panel = Panel(page, heading);
        var field = panel.GetByLabel($"New {singular} name");
        var dialog = page.GetByRole(AriaRole.Dialog);
        try
        {
            await panel.GetByRole(AriaRole.Button, new() { Name = addLabel }).ClickAsync();
            await Expect(panel.GetByText("Enter a name.")).ToBeVisibleAsync();

            await field.FillAsync(name);
            await panel.GetByRole(AriaRole.Button, new() { Name = addLabel }).ClickAsync();
            await Expect(Row(panel, name)).ToContainTextAsync("0 rooms");
            await ShotAsync(page, "admin-types-and-amenities");

            await field.FillAsync(name.ToUpperInvariant());
            await panel.GetByRole(AriaRole.Button, new() { Name = addLabel }).ClickAsync();
            await Expect(panel.GetByText(new Regex("^(An amenity|A room type) with this name already exists\\."))).ToBeVisibleAsync();

            // Rename in the row; Escape cancels and focus goes back to the Rename button.
            await Row(panel, name).GetByRole(AriaRole.Button, new() { NameRegex = new("^Rename") }).ClickAsync();
            var edit = panel.GetByLabel($"New name for {name}");
            await edit.FillAsync("QA discarded");
            await edit.PressAsync("Escape");
            await Expect(Row(panel, name)).ToBeVisibleAsync();
            await Expect(Row(panel, name).GetByRole(AriaRole.Button, new() { NameRegex = new("^Rename") })).ToBeFocusedAsync();
            await Row(panel, name).GetByRole(AriaRole.Button, new() { NameRegex = new("^Rename") }).ClickAsync();
            await edit.FillAsync(renamed);
            await Row(panel, name).GetByRole(AriaRole.Button, new() { NameRegex = new("^Save") }).ClickAsync();
            await Expect(Row(panel, renamed)).ToBeVisibleAsync();
            await Expect(panel.GetByRole(AriaRole.Row).Filter(new() { HasTextRegex = new Regex(Regex.Escape(name) + "(?! v2)") })).ToHaveCountAsync(0);

            // It is offered on the room form too.
            await GotoAsync(page, "/hotel-room/create");
            await Expect(Heading(page, "New room")).ToBeVisibleAsync();
            if (singular == "amenity")
                await Expect(page.GetByLabel(renamed)).ToBeVisibleAsync();
            else
                await Expect(page.GetByLabel("Type", new() { Exact = true }).Locator("option", new() { HasText = renamed })).ToHaveCountAsync(1);
            await GotoAsync(page, "/types-and-amenities");

            // Delete asks; Keep stays; Delete removes it.
            await Row(panel, renamed).GetByRole(AriaRole.Button, new() { NameRegex = new("^Delete") }).ClickAsync();
            await Expect(dialog.GetByRole(AriaRole.Heading, new() { Name = $"Delete {renamed}?" })).ToBeVisibleAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = $"Keep {singular}" }).ClickAsync();
            await Expect(Row(panel, renamed)).ToBeVisibleAsync();
            await Row(panel, renamed).GetByRole(AriaRole.Button, new() { NameRegex = new("^Delete") }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = $"Delete {singular}" }).ClickAsync();
            await Expect(Row(panel, renamed)).ToHaveCountAsync(0);
        }
        finally
        {
            await RemoveEntryAsync(page, heading, singular, name, renamed);
        }
    }

    private static async Task RemoveEntryAsync(IPage page, string heading, string singular, params string[] names)
    {
        try
        {
            await GotoAsync(page, "/types-and-amenities");
            var panel = Panel(page, heading);
            foreach (var name in names)
            {
                var row = Row(panel, name);
                await Expect(Heading(page, "Types and amenities")).ToBeVisibleAsync();
                if (await row.CountAsync() == 0)
                    continue;
                await row.GetByRole(AriaRole.Button, new() { NameRegex = new("^Delete") }).First.ClickAsync();
                await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = $"Delete {singular}" }).ClickAsync();
                await Expect(Row(panel, name)).ToHaveCountAsync(0);
            }
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException or TaskCanceledException)
        {
            Console.Error.WriteLine($"Could not remove test entries {string.Join(", ", names)}: {exception.Message}");
        }
    }

    [Theory]
    [InlineData("Amenities", "Wi-Fi")]
    [InlineData("Room types", "Standard")]
    public async Task AM_01_an_entry_in_use_cannot_be_deleted_and_says_which_rooms_to_change_first(string heading, string used)
    {
        var page = await SignedInAdminAsync();
        await GotoAsync(page, "/types-and-amenities");
        var panel = Panel(page, heading);
        var row = Row(panel, used);
        await Expect(row).ToBeVisibleAsync();
        await Expect(row.GetByRole(AriaRole.Button, new() { NameRegex = new("^Delete") })).ToBeEnabledAsync();

        await row.GetByRole(AriaRole.Button, new() { NameRegex = new("^Delete") }).ClickAsync();

        await Expect(panel.GetByText(new Regex($"{Regex.Escape(used)} is used by \\d+ rooms?\\. Change those rooms first\\."))).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Dialog)).ToBeHiddenAsync();
        await Expect(Row(panel, used)).ToBeVisibleAsync();
        await ShotAsync(page, "admin-types-and-amenities-in-use");
    }

    // ------------------------------------------------------------------ access

    [Theory]
    [InlineData("/hotels")]
    [InlineData("/types-and-amenities")]
    [InlineData("/hotel-room/create")]
    [InlineData("/hotel-rooms")]
    public async Task ID_04_a_visitor_who_is_not_signed_in_is_sent_to_sign_in_for_every_new_page(string path)
    {
        var page = await AdminPageAsync();

        await page.GotoAsync(path);

        await Expect(page).ToHaveURLAsync(new Regex(@"/login(\?.*)?$"));
    }

    [Theory]
    [InlineData("/hotel-rooms", "Rooms")]
    [InlineData("/hotel-room/create", "New room")]
    [InlineData("/hotel-room/edit/1", "Edit Harbour Suite")]
    [InlineData("/hotels", "Hotels")]
    [InlineData("/hotels/create", "New hotel")]
    [InlineData("/hotels/edit/1", "Edit Harbour Lights Hotel")]
    [InlineData("/types-and-amenities", "Types and amenities")]
    public async Task ID_04_a_guest_account_gets_access_denied_and_no_page_data(string path, string heading)
    {
        var account = GuestSite.RequireGuest();
        var page = await AdminPageAsync();
        await GotoAsync(page, "/login");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("sign ?in|log ?in", RegexOptions.IgnoreCase) }).ClickAsync();
        await KeycloakPage.SubmitAsync(page, account.Email, account.Password);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Access denied", Exact = true })).ToBeVisibleAsync();

        await page.GotoAsync(path);

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Access denied", Exact = true })).ToBeVisibleAsync();
        await Expect(Heading(page, heading)).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Main)).Not.ToContainTextAsync("Harbour");
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Hotels" })).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Types and amenities" })).ToHaveCountAsync(0);
    }

    // ------------------------------------------------------------------ accessibility and layout

    public static IEnumerable<TheoryDataRow<string, string, int>> AdminPages()
    {
        foreach (var width in new[] { 1280, 360 })
            foreach (var (path, heading) in new[]
                     {
                         ("/hotel-rooms", "Rooms"),
                         ("/hotel-room/create", "New room"),
                         ("/hotel-room/edit/1", "Edit Harbour Suite"),
                         ("/hotels", "Hotels"),
                         ("/hotels/create", "New hotel"),
                         ("/types-and-amenities", "Types and amenities"),
                     })
                yield return new TheoryDataRow<string, string, int>(path, heading, width)
                {
                    TestDisplayName = $"Accessibility {path} at {width}",
                };
    }

    [Theory]
    [MemberData(nameof(AdminPages))]
    public async Task Accessibility_the_admin_page_has_no_axe_violation_and_does_not_scroll_sideways(
        string path, string heading, int width)
    {
        var page = await SignedInAdminAsync();
        await page.SetViewportSizeAsync(width, width == 360 ? 740 : 800);

        await GotoAsync(page, path);

        await Expect(Heading(page, heading)).ToBeVisibleAsync();
        await Expect(page.GetByText("Loading")).ToHaveCountAsync(0);
        if (path.StartsWith("/hotel-room/edit", StringComparison.Ordinal))
            await Expect(page.Locator(".photo-list img.photo-image").First).ToBeVisibleAsync();
        await ShotAsync(page, "admin" + path.Replace('/', '-'));
        await AssertNoAxeViolationsAsync(page);
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth"),
            "The page scrolls sideways.");
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(360)]
    public async Task Accessibility_the_dialogs_and_error_states_have_no_axe_violation(int width)
    {
        var page = await SignedInAdminAsync();
        await page.SetViewportSizeAsync(width, width == 360 ? 740 : 800);
        await GotoAsync(page, "/hotel-rooms");
        await Expect(Row(page, "Garden Double")).ToBeVisibleAsync();

        await Row(page, "Garden Double").GetByRole(AriaRole.Button, new() { NameRegex = new("^Delete") }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await Expect(dialog).ToBeVisibleAsync();
        await ShotAsync(page, "admin-delete-dialog");
        // The table behind the dialog has the caption problem of CaptionBug, which has its own (skipped) test.
        await AssertNoAxeViolationsAsync(page, "aria-required-children");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Keep room" }).ClickAsync();

        await GotoAsync(page, "/hotel-room/create");
        await Expect(Heading(page, "New room")).ToBeVisibleAsync();
        await SaveRoomAsync(page);
        await Expect(ErrorSummary(page)).ToBeVisibleAsync();
        await AssertNoAxeViolationsAsync(page);
    }
}
