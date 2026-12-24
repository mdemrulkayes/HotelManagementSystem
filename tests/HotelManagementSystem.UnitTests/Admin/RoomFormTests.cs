using Bunit;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorServer.Pages.Rooms;
using Microsoft.AspNetCore.Components.Forms;

namespace HotelManagementSystem.UnitTests.Admin;

/// <summary>A3: the room form (M5-09 to M5-11, M5-14, M5-15, HT-04).</summary>
public sealed class RoomFormTests : AdminTestBase
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];

    public RoomFormTests()
    {
        Hotels.Rows.Add(new(2, "Hillside", "2 Hill", "UTC", 0, 2, true, 1, "h2"));
        Catalog.Rows[global::Business.Catalog.CatalogKind.Amenity].Add(new(3, "Balcony", 0));
    }

    private IRenderedComponent<RoomForm> Create() => Render<RoomForm>();

    private IRenderedComponent<RoomForm> Edit(bool hasBookings = false)
    {
        Rooms.Edit = FakeRoomAdmin.Existing(hasBookings);
        return Render<RoomForm>(p => p.Add(c => c.Id, 7));
    }

    private static void Fill(IRenderedComponent<RoomForm> page)
    {
        page.Find("#room-hotel").Change("1");
        page.Find("#room-name").Change("  Sea View 2 ");
        page.Find("#room-type").Change("1");
        page.Find("#room-guests").Change("3");
        page.Find("#room-rate").Change("99.90");
        page.Find("#room-size").Change("250");
        page.Find("#room-details").Change("Bright");
    }

    private static void Upload(IRenderedComponent<RoomForm> page, string name, byte[] content) =>
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(content, name));

    [Fact]
    public void A_new_room_is_saved_from_the_fields_in_the_order_of_the_photos_and_leads_back_to_the_list()
    {
        var page = Create();
        Fill(page);
        page.FindAll("input[type=checkbox]").Single(c => c.NextElementSibling!.TextContent == "Balcony").Change(true);
        Upload(page, "one.png", Png);
        Upload(page, "two.png", Png);
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Earlier photo 2").Click();

        page.Find("form").Submit();

        var (id, input, version) = Rooms.Saved!.Value;
        Assert.Null(id);
        Assert.Null(version);
        Assert.Equal(("Sea View 2", 1, 1, 3, 99.90m, 250m, "Bright"),
            (input.Name.Trim(), input.HotelId, input.TypeId, input.Occupancy, input.NightlyRate, input.SizeSqFt, input.Details));
        Assert.Equal([3], input.AmenityIds);
        Assert.Equal(["new2.png", "new1.png"], input.ImageFileNames);
        Assert.EndsWith("/hotel-rooms", Navigation.Uri);
        Assert.Equal("user-1", Rooms.LastActor!.UserId);
    }

    [Fact]
    public void Field_errors_of_the_service_show_on_the_fields_and_in_a_summary_that_takes_focus()
    {
        Rooms.SaveFailure = new FieldErrors().Add("name", "Enter the room name.").Add("images", "Add at least one photo.")
            .Add("nightlyRate", "The rate must be above 0.").Failure();
        var page = Create();

        page.Find("form").Submit();

        Assert.Equal("true", page.Find("#room-name").GetAttribute("aria-invalid"));
        Assert.Contains("room-name-error", page.Find("#room-name").GetAttribute("aria-describedby"));
        Assert.Equal("true", page.Find("#room-photos").GetAttribute("aria-invalid"));
        var summary = page.Find("#error-summary");
        Assert.Equal("alert", summary.GetAttribute("role"));
        Assert.Equal(["Enter the room name.", "The rate must be above 0.", "Add at least one photo."],
            summary.QuerySelectorAll("a").Select(a => a.TextContent));
        Assert.Equal(["#room-name", "#room-rate", "#room-photos"], summary.QuerySelectorAll("a").Select(a => a.GetAttribute("href")));
        Assert.Contains("error-summary", Focused);
        Assert.DoesNotContain("/hotel-rooms", Navigation.Uri);
    }

    [Fact]
    public void Every_photo_is_checked_by_the_store_and_a_refused_one_says_why_while_the_others_continue()
    {
        var page = Create();
        var input = page.FindComponent<InputFile>();

        input.UploadFiles(
            InputFileContent.CreateFromBinary(Png, "ok.png"),
            InputFileContent.CreateFromText("x", "menu.pdf"),
            InputFileContent.CreateFromBinary([1, 2, 3], "fake.jpg"));

        Assert.Single(page.FindAll(".photo-list li"));
        var rejected = page.Find(".banner-warning").TextContent;
        Assert.Contains("menu.pdf: use a JPG or PNG.", rejected);
        Assert.Contains("fake.jpg isn't a valid image.", rejected);
        Assert.Contains("photo 1", page.Find(".photo-list").TextContent);
    }

    [Fact]
    public async Task Saving_waits_for_an_upload_and_the_upload_shows_progress()
    {
        Images.Gate = new TaskCompletionSource();
        var page = Create();

        // The browser's upload call returns only when the handler is done, so it runs beside the test.
        var upload = Task.Run(() => Upload(page, "slow.png", Png), Token);

        page.WaitForAssertion(() =>
        {
            Assert.True(page.Find("button[type=submit]").HasAttribute("disabled"));
            Assert.Contains("Waiting for uploads", page.Markup);
            Assert.Equal("Uploading slow.png", page.Find("progress").GetAttribute("aria-label"));
        });
        Images.Gate.SetResult();
        await upload;

        page.WaitForAssertion(() => Assert.False(page.Find("button[type=submit]").HasAttribute("disabled")));
        Assert.Contains("slow.png added as photo 1.", page.Find("[role=status].visually-hidden").TextContent);
    }

    [Fact]
    public void A_removed_photo_is_only_marked_until_the_room_is_saved_and_can_be_brought_back()
    {
        var page = Edit();
        Assert.Equal("Edit Sea View", page.Find("h1").TextContent);

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Remove photo 1").Click();
        Assert.Contains("Removed when you save", page.Markup);
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Undo removing photo 1").Click();
        Assert.DoesNotContain("Removed when you save", page.Markup);

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Remove photo 1").Click();
        page.Find("form").Submit();

        var (id, input, version) = Rooms.Saved!.Value;
        Assert.Equal((7, "v7"), (id, version));
        Assert.Equal(["b.png"], input.ImageFileNames);
        Assert.Equal([2], input.AmenityIds);
    }

    [Fact]
    public void A_room_with_bookings_cannot_change_hotel()
    {
        var page = Edit(hasBookings: true);

        Assert.True(page.Find("#room-hotel").HasAttribute("disabled"));
        Assert.Contains("A room with bookings can't move to another hotel.", page.Markup);
    }

    [Fact]
    public void A_stale_version_is_explained_in_a_dialog_and_saving_stays_off_until_the_room_is_reloaded()
    {
        var page = Edit();
        page.Find("#room-name").Change("Changed");
        Rooms.SaveFailure = RowVersions.Changed("room");

        page.Find("form").Submit();

        var dialog = page.FindAll("dialog").Single(d => d.TextContent.Contains("This room changed"));
        Assert.Contains("This room changed while you were editing. Reload to see the latest version. Your changes weren't saved.",
            dialog.TextContent);
        page.FindAll("dialog button").Single(b => b.TextContent == "Stay here").Click();
        Assert.True(page.Find("button[type=submit]").HasAttribute("disabled"));

        Rooms.SaveFailure = null;
        page.Find("form").Submit();
        Assert.DoesNotContain("/hotel-rooms", Navigation.Uri);
        Assert.Equal("Changed", page.Find("#room-name").GetAttribute("value"));
    }

    [Fact]
    public void Reloading_after_a_conflict_brings_back_the_stored_room()
    {
        var page = Edit();
        page.Find("#room-name").Change("Changed");
        Rooms.SaveFailure = RowVersions.Changed("room");
        page.Find("form").Submit();

        page.FindAll("dialog button").Single(b => b.TextContent == "Reload room").Click();

        Assert.Equal("Sea View", page.Find("#room-name").GetAttribute("value"));
        Assert.False(page.Find("button[type=submit]").HasAttribute("disabled"));
    }

    [Fact]
    public void Other_refusals_show_the_service_text_and_failures_a_reference_only()
    {
        var page = Edit(hasBookings: false);
        Rooms.SaveFailure = new AppException(ErrorCodes.NotAllowed, "A room with bookings cannot move to another hotel.");
        page.Find("form").Submit();
        Assert.Contains("A room with bookings cannot move to another hotel.", page.Find(".banner-danger").TextContent);

        Rooms.SaveFailure = new InvalidOperationException("secret detail");
        page.Find("form").Submit();
        Assert.Contains("Reference:", page.Find(".banner-danger").TextContent);
        Assert.DoesNotContain("secret detail", page.Markup);
    }

    [Fact]
    public void Leaving_with_unsaved_changes_asks_first_and_leaving_without_changes_does_not()
    {
        var page = Edit();
        page.FindAll("button").Single(b => b.TextContent == "Cancel").Click();
        Assert.EndsWith("/hotel-rooms", Navigation.Uri);

        page = Edit();
        page.Find("#room-name").Change("Changed");
        page.FindAll("button").Single(b => b.TextContent == "Cancel").Click();
        Assert.Contains("Discard changes?", page.Find("dialog").TextContent);
        page.FindAll("dialog button").Single(b => b.TextContent == "Keep editing").Click();
        Assert.Equal("Changed", page.Find("#room-name").GetAttribute("value"));

        page.FindAll("button").Single(b => b.TextContent == "Cancel").Click();
        page.FindAll("dialog button").Single(b => b.TextContent == "Discard changes").Click();
        Assert.EndsWith("/hotel-rooms", Navigation.Uri);
    }

    [Fact]
    public void Following_a_link_with_unsaved_changes_is_stopped_and_asks_first()
    {
        var page = Create();
        page.Find("#room-name").Change("Draft");
        var before = Navigation.Uri;

        Navigation.NavigateTo("/hotels");

        Assert.Equal(before, Navigation.Uri);
        Assert.Contains("Discard changes?", page.Find("dialog").TextContent);
    }

    [Fact]
    public void A_missing_room_is_explained()
    {
        var page = Render<RoomForm>(p => p.Add(c => c.Id, 99));

        Assert.Contains("This room can't be edited", page.Markup);
        Assert.Empty(page.FindAll("form"));
    }

    [Theory]
    [InlineData(AppRoles.Admin, "Add a hotel")]
    [InlineData(AppRoles.Developer, "Ask an administrator to add one.")]
    public void Without_a_hotel_the_form_says_who_can_add_one(string role, string text)
    {
        State.SignIn(FakeState.Principal(role));
        Hotels.Rows.Clear();

        var page = Create();

        Assert.Contains(text, page.Find(".banner-warning").TextContent);
        Assert.Equal(role == AppRoles.Admin, page.FindAll(".banner-warning a").Count == 1);
    }

    [Fact]
    public void A_person_without_a_role_reads_nothing()
    {
        State.SignIn(FakeState.Principal(AppRoles.User));

        var page = Create();

        Assert.Null(Rooms.LastActor);
        Assert.Empty(page.FindAll("form"));
    }
}
