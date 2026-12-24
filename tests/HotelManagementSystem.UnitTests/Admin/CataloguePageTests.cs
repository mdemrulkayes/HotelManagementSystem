using Bunit;
using Business.Catalog;
using Business.Shared;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorServer.Pages.Catalogue;
using Microsoft.AspNetCore.Components.Web;

namespace HotelManagementSystem.UnitTests.Admin;

/// <summary>A5: room types and amenities (AM-01).</summary>
public sealed class CataloguePageTests : AdminTestBase
{
    private static AngleSharp.Dom.IElement Panel(IRenderedComponent<CatalogueList> page, string heading) =>
        page.FindAll("section").Single(s => s.QuerySelector("h2")!.TextContent == heading);

    [Fact]
    public void Types_and_amenities_are_listed_side_by_side_with_their_use()
    {
        var page = Render<CatalogueList>();

        var types = Panel(page, "Room types");
        Assert.Equal(2, types.QuerySelectorAll("tbody tr").Length);
        Assert.Contains("4 rooms", types.TextContent);
        Assert.Contains("1 room", Panel(page, "Amenities").TextContent);
    }

    [Fact]
    public void A_name_is_added_trimmed_and_the_field_is_ready_for_the_next()
    {
        var page = Render<CatalogueList>();
        var panel = Panel(page, "Amenities");

        panel.QuerySelector("input")!.Input("  Balcony ");
        panel.QuerySelector("form")!.Submit();

        Assert.Equal(["save Amenity new Balcony"], Catalog.Calls);
        panel = Panel(page, "Amenities");
        Assert.Equal("", panel.QuerySelector("input")!.GetAttribute("value") ?? "");
        Assert.Contains("Balcony was added.", panel.TextContent);
        Assert.Contains("amenities-new", Focused);
    }

    [Fact]
    public void A_refused_name_is_explained_on_the_field()
    {
        Catalog.SaveFailure = FieldErrors.One("name", "A room type with this name already exists.");
        var page = Render<CatalogueList>();
        var panel = Panel(page, "Room types");

        panel.QuerySelector("input")!.Input("Double");
        panel.QuerySelector("form")!.Submit();

        panel = Panel(page, "Room types");
        Assert.Contains("A room type with this name already exists.", panel.QuerySelector(".field-error")!.TextContent);
        Assert.Equal("true", panel.QuerySelector("input")!.GetAttribute("aria-invalid"));
    }

    [Fact]
    public void Renaming_happens_in_the_row_and_escape_cancels_and_returns_focus_to_the_button()
    {
        var page = Render<CatalogueList>();
        var panel = Panel(page, "Room types");

        panel.QuerySelectorAll("button").First(b => b.TextContent.Trim() == "Rename Suite").Click();
        panel = Panel(page, "Room types");
        panel.QuerySelector("tbody input")!.KeyDown(new KeyboardEventArgs { Key = "Escape" });

        panel = Panel(page, "Room types");
        Assert.Empty(panel.QuerySelectorAll("tbody input"));
        Assert.Contains("types-rename-2", Focused);

        panel.QuerySelectorAll("button").First(b => b.TextContent.Trim() == "Rename Suite").Click();
        panel = Panel(page, "Room types");
        panel.QuerySelector("tbody input")!.Input("Penthouse");
        panel = Panel(page, "Room types");
        panel.QuerySelectorAll("button").First(b => b.TextContent.Trim().StartsWith("Save")).Click();

        Assert.Contains("save RoomType 2 Penthouse", Catalog.Calls);
        Assert.Contains("Suite is now Penthouse.", Panel(page, "Room types").TextContent);
    }

    [Fact]
    public void A_name_in_use_cannot_be_deleted_and_the_row_says_which_rooms_to_change()
    {
        var page = Render<CatalogueList>();

        Panel(page, "Room types").QuerySelectorAll("button").First(b => b.TextContent.Trim() == "Delete Double").Click();

        Assert.Contains("Double is used by 4 rooms. Change those rooms first.", Panel(page, "Room types").TextContent);
        Assert.Empty(page.FindAll("dialog .dialog-title"));
        Assert.Empty(Catalog.Calls);
    }

    [Fact]
    public void An_unused_name_is_deleted_after_a_confirmation()
    {
        var page = Render<CatalogueList>();
        Panel(page, "Room types").QuerySelectorAll("button").First(b => b.TextContent.Trim() == "Delete Suite").Click();
        Assert.Contains("Delete Suite?", page.Find("dialog").TextContent);
        page.Find(".dialog-actions .btn-secondary").Click();
        Assert.Empty(Catalog.Calls);

        Panel(page, "Room types").QuerySelectorAll("button").First(b => b.TextContent.Trim() == "Delete Suite").Click();
        page.Find(".dialog-actions .btn-danger").Click();

        Assert.Equal(["delete RoomType 2"], Catalog.Calls);
        Assert.Contains("Suite was deleted.", Panel(page, "Room types").TextContent);
        Assert.Contains("types-caption", Focused);
    }

    [Fact]
    public void An_empty_list_says_what_to_do()
    {
        Catalog.Rows[CatalogKind.Amenity].Clear();

        var page = Render<CatalogueList>();

        Assert.Contains("No amenities yet. Add one above.", Panel(page, "Amenities").TextContent);
    }

    [Fact]
    public void A_failed_load_shows_a_reference_in_that_column_only()
    {
        Catalog.Failure = new InvalidOperationException("secret detail");

        var page = Render<CatalogueList>();

        Assert.Equal(2, page.FindAll(".banner-danger").Count);
        Assert.DoesNotContain("secret detail", page.Markup);
        Assert.Contains("Reference:", page.Markup);
    }
}
