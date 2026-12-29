using Bunit;
using Business.Dashboard;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Dashboard;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorServer.Pages.Dashboard;
using HotelManagementSystem.BlazorServer.Shared;
using HotelManagementSystem.UnitTests.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace HotelManagementSystem.UnitTests.Dashboard;

internal sealed class FakeDashboard : IDashboardService
{
    public Actor? LastActor { get; private set; }
    public List<(int? HotelId, DateOnly? From, DateOnly? To)> Calls { get; } = [];
    public Exception? Failure { get; set; }
    public TaskCompletionSource? Gate { get; set; }
    public DashboardData Data { get; set; } = Sample();

    public static DashboardFigures Figures(decimal percent = 15, int booked = 3, int available = 20, decimal revenue = 300,
        decimal tax = 30) => new(percent, booked, available, revenue, tax);

    public static DashboardData Sample(DashboardFigures? total = null, params HotelFigures[] hotels) =>
        new(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), total ?? Figures(), hotels, true, 0);

    public async Task<DashboardData> GetAsync(Actor a, int? hotelId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        LastActor = a;
        a.RequireRole(AppRoles.Admin);
        Calls.Add((hotelId, from, to));
        if (Gate is not null) await Gate.Task;
        if (Failure is not null) throw Failure;
        return Data;
    }
}

/// <summary>A1: the dashboard (DB-01, DB-02, EM-03, UX-03).</summary>
public sealed class DashboardPageTests : AdminTestBase
{
    private readonly FakeDashboard _dashboard = new();

    public DashboardPageTests() => Services.AddSingleton<IDashboardService>(_dashboard);

    private static string Text(AngleSharp.Dom.IElement element) => string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public void The_first_load_asks_for_the_default_period_and_shows_the_figures_and_the_period_it_got()
    {
        var page = Render<DashboardPage>();

        Assert.Equal([(null, null, null)], _dashboard.Calls);
        Assert.Equal("user-1", _dashboard.LastActor!.UserId);
        Assert.Equal("2027-01-01", page.Find("#dash-from").GetAttribute("value"));
        Assert.Equal("2027-01-31", page.Find("#dash-to").GetAttribute("value"));
        Assert.Equal("15%", Text(page.Find("#fig-occupancy + .figure-value")));
        Assert.Equal("300.00 USD", Text(page.Find("#fig-revenue + .figure-value")));
        Assert.Equal("30.00 USD", Text(page.Find("#fig-tax + .figure-value")));
        Assert.Contains("3 of 20 room-nights", page.Markup);
        Assert.Contains("1 Jan 2027 to 31 Jan 2027", page.Markup);
        Assert.Empty(page.FindAll(".dashboard-note"));
        Assert.Empty(page.FindAll(".banner"));
    }

    [Fact]
    public void The_meter_has_a_text_value_and_its_bar_never_passes_the_end()
    {
        _dashboard.Data = FakeDashboard.Sample(FakeDashboard.Figures(130, 13, 10));

        var page = Render<DashboardPage>();

        var meter = page.Find("[role=meter]");
        Assert.Equal("130", meter.GetAttribute("aria-valuenow"));
        Assert.Equal("130 percent", meter.GetAttribute("aria-valuetext"));
        Assert.Equal("Occupancy", meter.GetAttribute("aria-label"));
        Assert.Contains("width: 100%", page.Find(".meter-fill").GetAttribute("style"));
        Assert.Equal("130%", Text(page.Find("#fig-occupancy + .figure-value")));
    }

    [Fact]
    public void While_loading_a_skeleton_shows_and_no_figures()
    {
        _dashboard.Gate = new TaskCompletionSource();

        var page = Render<DashboardPage>();

        Assert.Contains("Loading the dashboard", page.Find(".loading-state").TextContent);
        Assert.Empty(page.FindAll(".figures"));
        Assert.Empty(page.FindAll(".error-state, .banner-danger"));

        _dashboard.Gate.SetResult();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".figures")));
        Assert.Empty(page.FindAll(".loading-state"));
    }

    [Fact]
    public void A_period_without_bookings_says_so_and_still_shows_zeros()
    {
        _dashboard.Data = FakeDashboard.Sample(FakeDashboard.Figures(0, 0, 20, 0, 0));

        var page = Render<DashboardPage>();

        Assert.Equal(["No bookings in this period."], page.FindAll(".dashboard-note").Select(Text));
        Assert.Equal("0%", Text(page.Find("#fig-occupancy + .figure-value")));
        Assert.Equal("0.00 USD", Text(page.Find("#fig-revenue + .figure-value")));
    }

    [Fact]
    public void Without_active_rooms_the_page_explains_the_zero_occupancy()
    {
        _dashboard.Data = FakeDashboard.Sample(FakeDashboard.Figures(0, 0, 0, 0, 0));

        var page = Render<DashboardPage>();

        Assert.Contains("No active rooms, so occupancy is 0%.", page.Markup);
        Assert.Contains("0 of 0 room-nights", page.Markup);
    }

    [Fact]
    public void Rooms_without_bookings_do_not_say_there_are_no_rooms()
    {
        _dashboard.Data = FakeDashboard.Sample(FakeDashboard.Figures(100, 5, 5, 500, 50));

        var page = Render<DashboardPage>();

        Assert.Empty(page.FindAll(".dashboard-note"));
    }

    [Fact]
    public void Hotels_show_in_a_table_with_a_bar_per_row_only_when_all_hotels_are_shown_and_there_are_two()
    {
        _dashboard.Data = FakeDashboard.Sample(FakeDashboard.Figures(),
            new HotelFigures(1, "Harbour", FakeDashboard.Figures(10, 2, 20, 200, 20)),
            new HotelFigures(2, "Hillside", FakeDashboard.Figures(5, 1, 20, 100, 10)));

        var page = Render<DashboardPage>();

        var rows = page.FindAll(".dashboard-hotels tbody tr");
        Assert.Equal(2, rows.Count);
        Assert.Contains("Harbour", rows[0].TextContent);
        Assert.Contains("10%", rows[0].TextContent);
        Assert.Contains("2 of 20", rows[0].TextContent);
        Assert.Contains("200.00 USD", rows[0].TextContent);
        Assert.Equal("Harbour occupancy", rows[0].QuerySelector("[role=meter]")!.GetAttribute("aria-label"));

        // One hotel in the answer: no table. Choosing a hotel: no table either.
        _dashboard.Data = FakeDashboard.Sample(FakeDashboard.Figures(),
            new HotelFigures(1, "Harbour", FakeDashboard.Figures()));
        page.Find("form").Submit();
        Assert.Empty(page.FindAll(".dashboard-hotels"));
    }

    [Fact]
    public void A_chosen_hotel_hides_the_hotel_table()
    {
        Hotels.Rows.Add(new(2, "Hillside", "2 Hill", "UTC", 0, 2, true, 1, "h2"));
        _dashboard.Data = FakeDashboard.Sample(FakeDashboard.Figures(),
            new HotelFigures(1, "Harbour", FakeDashboard.Figures()), new HotelFigures(2, "Hillside", FakeDashboard.Figures()));
        var page = Render<DashboardPage>();
        Assert.NotEmpty(page.FindAll(".dashboard-hotels"));

        page.Find("#dash-hotel").Change("2");
        page.Find("form").Submit();

        Assert.Equal(2, _dashboard.Calls[^1].HotelId);
        Assert.Empty(page.FindAll(".dashboard-hotels"));
    }

    [Fact]
    public void The_hotel_and_dates_are_sent_when_shown()
    {
        var page = Render<DashboardPage>();

        page.Find("#dash-hotel").Change("1");
        page.Find("#dash-from").Change("2027-02-01");
        page.Find("#dash-to").Change("2027-02-10");
        page.Find("form").Submit();

        Assert.Equal((1, new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 10)), _dashboard.Calls[^1]);
        Assert.Equal(["All", "Harbour"], page.FindAll("#dash-hotel option").Select(o => o.TextContent));
    }

    [Fact]
    public void A_last_day_before_the_first_is_a_field_error_and_nothing_is_asked()
    {
        var page = Render<DashboardPage>();

        page.Find("#dash-from").Change("2027-02-10");
        page.Find("#dash-to").Change("2027-02-01");
        page.Find("form").Submit();

        Assert.Single(_dashboard.Calls);
        Assert.Contains("not before the first day", page.Find("#dash-to-error").TextContent);
        Assert.Equal("true", page.Find("#dash-to").GetAttribute("aria-invalid"));
        Assert.NotEmpty(page.FindAll(".figures"));

        page.Find("#dash-to").Change("2027-02-12");
        page.Find("form").Submit();
        Assert.Empty(page.FindAll("#dash-to-error"));
    }

    [Fact]
    public void An_empty_date_is_a_field_error()
    {
        var page = Render<DashboardPage>();

        page.Find("#dash-from").Change("");
        page.Find("form").Submit();

        Assert.Equal("Choose the first day.", Text(page.Find("#dash-from-error")));
        Assert.Single(_dashboard.Calls);
    }

    [Fact]
    public void A_refusal_of_the_period_by_the_service_shows_on_its_field()
    {
        var page = Render<DashboardPage>();
        _dashboard.Failure = FieldErrors.One("to", "Choose a period of at most 366 days.");

        page.Find("#dash-to").Change("2029-01-01");
        page.Find("form").Submit();

        Assert.Equal("Choose a period of at most 366 days.", Text(page.Find("#dash-to-error")));
        Assert.NotEmpty(page.FindAll(".figures"));
        Assert.Empty(page.FindAll(".banner-danger"));
    }

    [Fact]
    public void A_failure_shows_a_message_with_a_reference_and_never_the_exception_and_can_be_retried()
    {
        _dashboard.Failure = new InvalidOperationException("secret connection detail");

        var page = Render<DashboardPage>();

        Assert.DoesNotContain("secret connection detail", page.Markup);
        Assert.Contains("Something went wrong on our side. Try again.", page.Find(".banner-danger").TextContent);
        Assert.Contains("Reference:", page.Find(".banner-danger").TextContent);
        Assert.Empty(page.FindAll(".figures"));

        _dashboard.Failure = null;
        page.FindAll(".banner-danger button").Single(b => b.TextContent.Contains("Try again")).Click();

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".figures")));
        Assert.Empty(page.FindAll(".banner-danger"));
    }

    [Fact]
    public void A_refusal_by_the_service_shows_its_own_text()
    {
        _dashboard.Failure = new AppException(ErrorCodes.NotFound, "Hotel not found.");

        var page = Render<DashboardPage>();

        Assert.Contains("Hotel not found.", page.Find(".banner-danger").TextContent);
        Assert.DoesNotContain("Reference:", page.Markup);
    }

    [Fact]
    public void A_second_press_while_loading_is_ignored()
    {
        var page = Render<DashboardPage>();
        _dashboard.Gate = new TaskCompletionSource();

        page.Find("form").Submit();
        Assert.True(page.Find("form button[type=submit]").HasAttribute("disabled"));
        page.Find("form").Submit();

        Assert.Equal(2, _dashboard.Calls.Count);
        _dashboard.Gate.SetResult();
        page.WaitForAssertion(() => Assert.False(page.Find("form button[type=submit]").HasAttribute("disabled")));
    }

    [Fact]
    public void Email_that_is_off_is_said_so_and_does_not_block_the_figures()
    {
        _dashboard.Data = _dashboard.Data with { EmailEnabled = false };

        var page = Render<DashboardPage>();

        Assert.Equal("Email is off. Bookings still work. Add mail settings to send messages.", Text(page.Find(".banner-info")));
        Assert.NotEmpty(page.FindAll(".figures"));
    }

    [Theory]
    [InlineData(1, "1 booking email failed.")]
    [InlineData(4, "4 booking emails failed.")]
    public void Failing_emails_are_counted_with_a_link_to_the_bookings(int count, string text)
    {
        _dashboard.Data = _dashboard.Data with { EmailFailedCount = count };

        var page = Render<DashboardPage>();

        var banner = page.Find(".banner-warning");
        Assert.Contains(text, Text(banner));
        Assert.Equal("bookings?emailFailed=true", banner.QuerySelector("a")!.GetAttribute("href"));
        Assert.Equal("View bookings", banner.QuerySelector("a")!.TextContent);
    }

    [Fact]
    public void A_developer_is_led_to_the_rooms_and_the_figures_are_not_read()
    {
        State.SignIn(FakeState.Principal(AppRoles.Developer));

        var page = Render<DashboardPage>();

        Assert.EndsWith("/hotel-rooms", Navigation.Uri);
        Assert.Empty(_dashboard.Calls);
        Assert.Empty(page.FindAll("form"));
    }

    [Fact]
    public void Someone_without_a_staff_role_reads_nothing()
    {
        State.SignIn(FakeState.Principal(AppRoles.User));

        var page = Render<DashboardPage>();

        Assert.Empty(_dashboard.Calls);
        Assert.Empty(page.FindAll(".figures"));
    }

    [Fact]
    public void If_the_hotel_filter_cannot_load_the_figures_still_show_with_a_notice()
    {
        Hotels.Failure = new InvalidOperationException("down");

        var page = Render<DashboardPage>();

        Assert.Contains("The hotel filter could not be loaded.", page.Find(".banner-warning").TextContent);
        Assert.Empty(page.FindAll("#dash-hotel"));
        Assert.NotEmpty(page.FindAll(".figures"));
    }

    [Fact]
    public void The_navigation_offers_the_dashboard_to_an_admin_only()
    {
        var admin = Render<NavMenu>(p => p.AddCascadingValue(Task.FromResult(new Microsoft.AspNetCore.Components.Authorization.AuthenticationState(FakeState.Principal(AppRoles.Admin)))));
        Assert.Equal(["", "hotel-rooms", "bookings", "reviews", "hotels", "types-and-amenities", "profile"],
            admin.Find(".sidebar nav").QuerySelectorAll("a").Select(a => a.GetAttribute("href")));
        Assert.Equal("Dashboard", admin.Find(".sidebar nav a").TextContent);

        var developer = Render<NavMenu>(p => p.AddCascadingValue(Task.FromResult(new Microsoft.AspNetCore.Components.Authorization.AuthenticationState(FakeState.Principal(AppRoles.Developer)))));
        Assert.Equal(["hotel-rooms", "profile"],
            developer.Find(".sidebar nav").QuerySelectorAll("a").Select(a => a.GetAttribute("href")));
    }
}
