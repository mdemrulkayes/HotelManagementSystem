using Bunit;
using Business.Rooms;
using Common.Contracts.Accounts;
using HotelManagementSystem.BlazorServer.Pages.Rooms;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.Extensions.DependencyInjection;

namespace HotelManagementSystem.UnitTests.Admin;

/// <summary>A2: the room list (M5-09, M5-12, M5-13, AM-02).</summary>
public sealed class RoomListTests : AdminTestBase
{
    [Fact]
    public void Rooms_are_listed_with_hotel_type_rate_and_status_and_each_action_names_its_room()
    {
        Rooms.Rows.AddRange([FakeRoomAdmin.Row(1, "Sea View"), FakeRoomAdmin.Row(2, "Garden", active: false)]);

        var page = Render<RoomList>();

        var rows = page.FindAll("tbody tr");
        Assert.Equal(2, rows.Count);
        // Sorted by name: Garden first.
        Assert.Contains("Harbour", rows[1].TextContent);
        Assert.Contains("Double", rows[1].TextContent);
        Assert.Contains("120.50 USD", rows[1].TextContent);
        Assert.Contains("Inactive", rows[0].TextContent);
        Assert.Equal(["Edit Sea View", "Deactivate Sea View", "Delete Sea View"],
            rows[1].QuerySelectorAll(".row-actions > *").Select(e => e.TextContent.Trim()));
        Assert.Equal(["Edit Garden", "Activate Garden", "Delete Garden"],
            rows[0].QuerySelectorAll(".row-actions > *").Select(e => e.TextContent.Trim()));
        Assert.Equal("2 rooms", page.Find(".result-count").TextContent);
        Assert.Equal("user-1", Rooms.LastActor!.UserId);
    }

    [Fact]
    public void A_filter_and_a_sort_are_sent_to_the_service_and_the_page_is_announced()
    {
        Rooms.Rows.AddRange([FakeRoomAdmin.Row(1, "Sea View"), FakeRoomAdmin.Row(2, "Garden", hotelId: 2)]);
        Hotels.Rows.Add(new(2, "Hillside", "2 Hill", "UTC", 0, 2, true, 1, "h2"));
        var page = Render<RoomList>();

        page.Find("#filter-hotel").Change("2");
        page.Find("#filter-status").Change("active");

        Assert.Equal(2, Rooms.LastQuery!.HotelId);
        Assert.True(Rooms.LastQuery.IsActive);
        Assert.Equal("1 room", page.Find(".result-count").TextContent);

        page.FindAll("th button").Single(b => b.TextContent == "Rate").Click();
        Assert.Equal(RoomSort.Rate, Rooms.LastQuery!.Sort);
        Assert.False(Rooms.LastQuery.Descending);
        Assert.Equal("ascending", page.Find("th[aria-sort]").GetAttribute("aria-sort"));
        page.FindAll("th button").Single(b => b.TextContent == "Rate").Click();
        Assert.True(Rooms.LastQuery.Descending);
    }

    [Fact]
    public void A_long_list_is_paged_by_25()
    {
        Rooms.Rows.AddRange(Enumerable.Range(1, 30).Select(i => FakeRoomAdmin.Row(i, $"Room {i:00}")));
        var page = Render<RoomList>();

        Assert.Equal(25, page.FindAll("tbody tr").Count);
        Assert.Contains("Page 1 of 2", page.Find(".pager").TextContent);

        page.FindAll(".pager button").Single(b => b.TextContent == "Next").Click();

        Assert.Equal(5, page.FindAll("tbody tr").Count);
        Assert.Equal(2, Rooms.LastQuery!.Page);
        Assert.True(page.FindAll(".pager button").Single(b => b.TextContent == "Next").HasAttribute("disabled"));
    }

    [Fact]
    public void An_empty_list_and_an_empty_filter_say_so_with_one_action()
    {
        var page = Render<RoomList>();
        Assert.Contains("No rooms yet.", page.Markup);
        Assert.Single(page.FindAll(".empty-state a"));

        Rooms.Rows.Add(FakeRoomAdmin.Row(1, "Sea View", active: false));
        page = Render<RoomList>();
        page.Find("#filter-status").Change("active");

        Assert.Contains("No rooms match these filters.", page.Markup);
        page.FindAll(".empty-state button").Single(b => b.TextContent == "Clear filters").Click();
        Assert.Single(page.FindAll("tbody tr"));
    }

    [Fact]
    public void Deleting_asks_first_names_the_room_and_moves_focus_to_the_table()
    {
        Rooms.Rows.AddRange([FakeRoomAdmin.Row(1, "Sea View"), FakeRoomAdmin.Row(2, "Garden")]);
        var page = Render<RoomList>();

        page.FindAll("tbody button").First(b => b.TextContent.Trim() == "Delete Garden").Click();
        Assert.Contains("Delete Garden?", page.Find("dialog").TextContent);
        Assert.Contains("Its bookings are kept.", page.Find("dialog").TextContent);
        Assert.Empty(Rooms.Calls);
        page.Find(".dialog-actions .btn-secondary").Click();
        Assert.Empty(Rooms.Calls);

        page.FindAll("tbody button").First(b => b.TextContent.Trim() == "Delete Garden").Click();
        page.Find(".dialog-actions .btn-danger").Click();

        Assert.Equal(["delete 2 v2"], Rooms.Calls);
        Assert.Single(page.FindAll("tbody tr"));
        Assert.Contains("Garden was deleted.", page.Markup);
        Assert.Contains("rooms-caption", Focused);
    }

    [Fact]
    public void Deactivating_asks_first_and_activating_does_not()
    {
        Rooms.Rows.AddRange([FakeRoomAdmin.Row(1, "Sea View"), FakeRoomAdmin.Row(2, "Garden", active: false)]);
        var page = Render<RoomList>();

        page.FindAll("tbody button").First(b => b.TextContent.Trim() == "Deactivate Sea View").Click();
        Assert.Contains("Guests won't see it. Existing bookings stay.", page.Find("dialog").TextContent);
        page.Find(".dialog-actions .btn-primary").Click();
        page.FindAll("tbody button").First(b => b.TextContent.Trim() == "Activate Garden").Click();

        Assert.Equal(["deactivate 1 v1", "activate 2 v2"], Rooms.Calls);
    }

    [Fact]
    public void A_refusal_stays_in_the_dialog_with_the_service_text_and_other_failures_show_a_reference_only()
    {
        Rooms.Rows.Add(FakeRoomAdmin.Row(1, "Sea View"));
        var page = Render<RoomList>();
        page.Find("tbody button.btn-delete").Click();
        Rooms.Failure = global::Business.Shared.RowVersions.Changed("room");

        page.Find(".dialog-actions .btn-danger").Click();

        Assert.Contains("The room has changed since you opened it.", page.Find("dialog").TextContent);
        Rooms.Failure = new InvalidOperationException("secret detail");
        page.Find(".dialog-actions .btn-danger").Click();
        Assert.Contains("Reference:", page.Find("dialog").TextContent);
        Assert.DoesNotContain("secret detail", page.Markup);
    }

    [Fact]
    public void A_failed_load_shows_a_reference_and_no_exception_text_and_can_be_retried()
    {
        Rooms.Rows.Add(FakeRoomAdmin.Row(1, "Sea View"));
        Rooms.Failure = new InvalidOperationException("secret detail");

        var page = Render<RoomList>();

        Assert.Contains("Reference:", page.Markup);
        Assert.DoesNotContain("secret detail", page.Markup);
        Rooms.Failure = null;
        page.FindAll("button").Single(b => b.TextContent == "Try again").Click();
        Assert.Single(page.FindAll("tbody tr"));
    }

    [Fact]
    public void A_page_that_lost_its_role_no_longer_deletes()
    {
        Rooms.Rows.Add(FakeRoomAdmin.Row(1, "Sea View"));
        var page = Render<RoomList>();
        page.Find("tbody button.btn-delete").Click();
        State.SignIn(FakeState.Principal(AppRoles.User));

        page.Find(".dialog-actions .btn-danger").Click();

        Assert.Empty(Rooms.Calls);
    }

    [Fact]
    public void A_developer_can_manage_rooms()
    {
        State.SignIn(FakeState.Principal(AppRoles.Developer));
        Rooms.Rows.Add(FakeRoomAdmin.Row(1, "Sea View"));
        var page = Render<RoomList>();

        page.Find("tbody button.btn-delete").Click();
        page.Find(".dialog-actions .btn-danger").Click();

        Assert.Equal(["delete 1 v1"], Rooms.Calls);
    }

    [Fact]
    public void The_notice_of_a_saved_room_shows_once()
    {
        Services.GetRequiredService<Notices>().Success("Sea View was saved.");

        var page = Render<RoomList>();

        Assert.Contains("Sea View was saved.", page.Find(".banner-success").TextContent);
    }
}
