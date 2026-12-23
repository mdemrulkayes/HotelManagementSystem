using System.Net;
using Bunit;
using Business.Core;
using Common.Contracts.Accounts;
using Common.Contracts.Rooms;
using HotelManagementSystem.BlazorServer.Data;
using HotelManagementSystem.BlazorServer.Pages.Authentication;
using HotelManagementSystem.BlazorServer.Pages.HotelRoom;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RoomList = HotelManagementSystem.BlazorServer.Pages.HotelRoom.Index;

namespace HotelManagementSystem.UnitTests.Admin;

public sealed class AdminPageTests : BunitContext
{
    private readonly FakeAuthentication _authentication = FakeAuthentication.SignedIn();
    private readonly FakeRooms _rooms = new();
    private readonly FakeFiles _files = new();

    public AdminPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IAuthenticationService>(_authentication);
        Services.AddSingleton<IHotelRepository>(_rooms);
        Services.AddSingleton<IHotelImagesRepository>(_rooms);
        Services.AddSingleton<IFileUpload>(_files);
        Services.AddSingleton<Notices>();
    }

    private static HotelRoomDTO Room(int id, string name, params string[] images) => new()
    {
        Id = id,
        Name = name,
        Details = "Details",
        RegularRate = 90,
        HotelRoomImages = images.Select(url => new HotelRoomImageDTO { RoomImageUrl = url }).ToList(),
    };

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    [Fact]
    public void The_room_list_searches_and_names_each_row_action()
    {
        _rooms.Rooms.AddRange([Room(1, "Sea View"), Room(2, "Garden")]);

        var page = Render<RoomList>();
        Assert.Equal("Delete Garden", page.Find("tbody button").TextContent.Trim());
        Assert.Contains("90.00 USD", page.Markup);

        page.Find("#room-search").Input("sea");

        Assert.Single(page.FindAll("tbody tr"));
    }

    [Fact]
    public void Deleting_a_room_asks_first_and_reports_success()
    {
        _rooms.Rooms.Add(Room(1, "Sea View"));
        var page = Render<RoomList>();

        page.Find("tbody button").Click();
        Assert.Single(_rooms.Rooms);
        page.Find(".dialog-actions .btn-danger").Click();

        Assert.Empty(_rooms.Rooms);
        Assert.Contains("Hotel Room Deleted successfully", page.Markup);
    }

    [Fact]
    public void A_failed_delete_shows_a_reference_and_no_exception_text()
    {
        _rooms.Rooms.Add(Room(1, "Sea View"));
        var page = Render<RoomList>();
        page.Find("tbody button").Click();
        _rooms.Failure = new InvalidOperationException("secret detail");

        page.Find(".dialog-actions .btn-danger").Click();

        Assert.Contains("Reference:", page.Find("dialog").TextContent);
        Assert.DoesNotContain("secret detail", page.Markup);
    }

    [Fact]
    public void A_failed_load_shows_a_reference_and_no_exception_text()
    {
        _rooms.Failure = new InvalidOperationException("secret detail");

        var page = Render<RoomList>();

        Assert.Contains("Reference:", page.Markup);
        Assert.DoesNotContain("secret detail", page.Markup);
    }

    [Theory]
    [InlineData(99, true, false)]
    [InlineData(1, false, false)]
    [InlineData(1, true, true)]
    public void Editing_a_missing_inactive_or_deleted_room_says_so(int id, bool active, bool deleted)
    {
        var room = Room(1, "Sea View");
        room.IsActive = active;
        room.IsDeleted = deleted;
        _rooms.Rooms.Add(room);

        var page = Render<CreateEdit>(p => p.Add(c => c.Id, id));

        Assert.Contains("This room can't be edited", page.Markup);
        Assert.Empty(page.FindAll("form"));
    }

    [Fact]
    public void A_removed_photo_is_deleted_only_after_the_update_is_saved()
    {
        _rooms.Rooms.Add(Room(1, "Sea View", "http://admin.test/RoomImages/a.png", "http://admin.test/RoomImages/b.png"));
        var page = Render<CreateEdit>(p => p.Add(c => c.Id, 1));

        page.Find(".photo-list button").Click();
        Assert.Empty(_files.Deleted);
        page.Find("form").Submit();

        Assert.Equal("http://admin.test/RoomImages/a.png", Assert.Single(_files.Deleted));
        Assert.Equal("http://admin.test/RoomImages/b.png", Assert.Single(_rooms.Images).RoomImageUrl);
        Assert.EndsWith("/hotel-rooms", Navigation.Uri);
    }

    [Fact]
    public void A_new_room_needs_a_photo_and_a_rejected_file_is_explained()
    {
        var page = Render<CreateEdit>();
        Assert.True(page.Find("button[type=submit]").HasAttribute("disabled"));

        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("x", "notes.txt"));

        Assert.Contains("notes.txt: Only .jpg, .jpeg and .png files can be uploaded.", page.Markup);
        Assert.True(page.Find("button[type=submit]").HasAttribute("disabled"));
    }

    [Fact]
    public void An_account_without_an_admin_role_is_told_why_it_stays_signed_out()
    {
        _authentication.SignInRole = "User";
        var page = Render<Login>();

        page.Find("input[type=email]").Change("guest@example.test");
        page.Find("input[type=password]").Change("Password1!");
        page.Find("form").Submit();

        Assert.Contains(LoginBase.NotAdministratorText, page.Find(".banner").TextContent);
        Assert.False(_authentication.IsLoggedIn);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, """{"errorMessage":"secret detail","referenceId":"abc123"}""",
        "Something went wrong on our side. Try again.")]
    [InlineData(HttpStatusCode.BadRequest, """{"errorMessage":"Too short.</br />Needs a digit.</br />"}""",
        "Too short.\nNeeds a digit.")]
    [InlineData(HttpStatusCode.BadGateway, "<html>secret detail</html>", "Something went wrong on our side. Try again.")]
    public async Task Account_failures_carry_text_for_people(HttpStatusCode status, string body, string expected)
    {
        var client = new HttpClient(new JsonHandler(status, body)) { BaseAddress = new Uri("http://api.test/api/") };
        var service = new AuthenticationService(client,
            new ProtectedSessionStorage(JSInterop.JSRuntime, new EphemeralDataProtectionProvider()),
            NullLogger<AuthenticationService>.Instance);

        var failure = await Assert.ThrowsAsync<AccountException>(
            () => service.ForgotPassword(new ForgotPasswordDTO { Email = "a@example.test" }));

        Assert.Equal(expected, failure.Message);
    }
}
