using Bunit;
using Business.Catalog;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorServer.Pages.Hotels;

namespace HotelManagementSystem.UnitTests.Admin;

/// <summary>A4: hotels (HT-01, HT-02, HT-04).</summary>
public sealed class HotelPageTests : AdminTestBase
{
    [Fact]
    public void Hotels_are_listed_with_their_rules_and_an_edit_link_naming_each()
    {
        Hotels.Rows.Add(new(2, "Hillside", "2 Hill", "Europe/Paris", 7.5m, 0, false, 0, "h2"));

        var page = Render<HotelList>();

        var rows = page.FindAll("tbody tr");
        Assert.Equal(2, rows.Count);
        Assert.Contains("Harbour", rows[0].TextContent);
        Assert.Contains("10", rows[0].TextContent);
        Assert.Contains("Inactive", rows[1].TextContent);
        Assert.Equal("Edit Hillside", rows[1].QuerySelector("a")!.TextContent.Trim());
        Assert.Equal("hotels/edit/2", rows[1].QuerySelector("a")!.GetAttribute("href"));
        Assert.Empty(page.FindAll("tbody button"));
        Assert.Equal("user-1", Hotels.LastActor!.UserId);
    }

    [Fact]
    public void With_no_hotel_the_page_offers_the_first_one()
    {
        Hotels.Rows.Clear();

        var page = Render<HotelList>();

        Assert.Contains("No hotels yet.", page.Markup);
    }

    [Fact]
    public void A_developer_reads_nothing()
    {
        State.SignIn(FakeState.Principal(AppRoles.Developer));
        Hotels.Rows.Clear();
        Hotels.Rows.Add(new(1, "Harbour", "1 Quay", "UTC", 10m, 2, true, 3, "h1"));

        var page = Render<HotelList>();

        // The service refuses a Developer, and the page shows its own text.
        Assert.Contains("You do not have access to this.", page.Markup);
        Assert.Empty(page.FindAll("tbody tr"));
    }

    [Fact]
    public void A_new_hotel_starts_with_the_defaults_and_is_saved_as_typed()
    {
        var page = Render<HotelForm>();
        Assert.Equal("0", page.Find("#hotel-tax").GetAttribute("value"));
        Assert.Equal("2", page.Find("#hotel-window").GetAttribute("value"));
        Assert.True(page.Find("#hotel-active").HasAttribute("checked"));
        Assert.Contains("Changes affect new bookings only.", page.Markup);

        page.Find("#hotel-name").Change("Hillside");
        page.Find("#hotel-address").Change("2 Hill Road");
        page.Find("#hotel-zone").Change("Europe/Paris");
        page.Find("#hotel-tax").Change("12.5");
        page.Find("#hotel-window").Change("7");
        page.Find("form").Submit();

        var (id, input, version) = Hotels.Saved!.Value;
        Assert.Null(id);
        Assert.Null(version);
        Assert.Equal(new HotelInput("Hillside", "2 Hill Road", "Europe/Paris", 12.5m, 7, true), input);
        Assert.EndsWith("/hotels", Navigation.Uri);
    }

    [Fact]
    public void Field_errors_of_the_service_show_on_the_fields_and_in_the_summary()
    {
        Hotels.SaveFailure = new FieldErrors().Add("name", "A hotel with this name already exists.")
            .Add("timeZone", "Choose a time zone from the list.").Failure();
        var page = Render<HotelForm>();

        page.Find("form").Submit();

        Assert.Equal("true", page.Find("#hotel-name").GetAttribute("aria-invalid"));
        Assert.Equal("true", page.Find("#hotel-zone").GetAttribute("aria-invalid"));
        Assert.Equal(["#hotel-name", "#hotel-zone"], page.FindAll("#error-summary a").Select(a => a.GetAttribute("href")));
        Assert.Contains("error-summary", Focused);
    }

    [Fact]
    public void Deactivating_a_hotel_asks_first_and_keeping_it_saves_nothing()
    {
        var page = Render<HotelForm>(p => p.Add(c => c.Id, 1));
        Assert.Equal("Edit Harbour", page.Find("h1").TextContent);

        page.Find("#hotel-active").Change(false);
        page.Find("form").Submit();
        Assert.Contains("Deactivate Harbour?", page.Find("dialog").TextContent);
        Assert.Null(Hotels.Saved);
        page.FindAll("dialog button").Single(b => b.TextContent == "Keep hotel active").Click();
        Assert.Null(Hotels.Saved);

        page.Find("form").Submit();
        page.FindAll("dialog button").Single(b => b.TextContent == "Deactivate hotel").Click();

        var (id, input, version) = Hotels.Saved!.Value;
        Assert.Equal((1, "h1", false), (id, version, input.IsActive));
    }

    [Fact]
    public void A_stale_hotel_is_explained_and_can_be_reloaded()
    {
        var page = Render<HotelForm>(p => p.Add(c => c.Id, 1));
        page.Find("#hotel-name").Change("Changed");
        Hotels.SaveFailure = RowVersions.Changed("hotel");

        page.Find("form").Submit();

        Assert.Contains("This hotel changed while you were editing", page.Find(".banner-warning").TextContent);
        Assert.True(page.Find("button[type=submit]").HasAttribute("disabled"));
        page.FindAll("button").Single(b => b.TextContent == "Reload hotel").Click();
        Assert.Equal("Harbour", page.Find("#hotel-name").GetAttribute("value"));
    }

    [Fact]
    public void A_missing_hotel_is_explained()
    {
        var page = Render<HotelForm>(p => p.Add(c => c.Id, 99));

        Assert.Contains("This hotel can't be edited", page.Markup);
    }

    [Fact]
    public void An_unexpected_failure_shows_a_reference_only()
    {
        Hotels.SaveFailure = new InvalidOperationException("secret detail");
        var page = Render<HotelForm>();

        page.Find("form").Submit();

        Assert.Contains("Reference:", page.Find(".banner-danger").TextContent);
        Assert.DoesNotContain("secret detail", page.Markup);
    }
}
