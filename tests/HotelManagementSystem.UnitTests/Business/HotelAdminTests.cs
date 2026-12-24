using Business.Catalog;
using Business.Shared;
using Common.Contracts.Shared;
using Microsoft.EntityFrameworkCore;

namespace HotelManagementSystem.UnitTests.Business;

public sealed class HotelAdminTests : IAsyncLifetime
{
    private SqlDatabase? _database;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SqlDatabase Database => _database!;

    public async ValueTask InitializeAsync() => _database = await SqlDatabase.CreateAsync();

    public async ValueTask DisposeAsync()
    {
        if (_database is not null)
            await _database.DisposeAsync();
    }

    private HotelAdminService Service(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
        new(Database.Factory(interceptors));

    private static HotelInput Input(string name = "Grand", string zone = "Europe/London", decimal tax = 12.5m,
        int window = 3, bool active = true) => new(name, "1 Main Street", zone, tax, window, active);

    private static async Task<AppException> RefusedAsync(Func<Task> action) =>
        await Assert.ThrowsAsync<AppException>(action);

    private static void AssertField(AppException failure, string field)
    {
        Assert.Equal(ErrorCodes.ValidationFailed, failure.Code);
        Assert.NotNull(failure.Errors);
        Assert.True(failure.Errors!.ContainsKey(field), $"No error for {field}: {string.Join(',', failure.Errors.Keys)}");
    }

    [Fact]
    public async Task An_admin_creates_edits_and_deactivates_a_hotel()
    {
        var service = Service();

        var created = await service.SaveAsync(CatalogData.Admin, null, Input(), null, Token);
        Assert.Equal("Grand", created.Name);
        Assert.Equal(0, created.RoomCount);
        Assert.NotEmpty(created.Version);

        var edited = await service.SaveAsync(CatalogData.Admin, created.Id,
            Input("  Grand Plaza ", "Pacific/Auckland", 15, 0), created.Version, Token);
        Assert.Equal("Grand Plaza", edited.Name);
        Assert.Equal("Pacific/Auckland", edited.TimeZone);
        Assert.Equal(15, edited.TaxPercent);
        Assert.Equal(0, edited.CancellationWindowDays);
        Assert.NotEqual(created.Version, edited.Version);

        var off = await service.SaveAsync(CatalogData.Admin, created.Id, Input("Grand Plaza", active: false),
            edited.Version, Token);
        Assert.False(off.IsActive);
        Assert.False((await service.GetAsync(CatalogData.Admin, created.Id, Token)).IsActive);
    }

    [Fact]
    public async Task A_hotel_created_inactive_with_no_cancellation_window_is_stored_as_given()
    {
        var saved = await Service().SaveAsync(CatalogData.Admin, null,
            Input(window: 0, active: false), null, Token);

        await using var db = Database.Context();
        var row = await db.Hotels.SingleAsync(h => h.Id == saved.Id, Token);
        Assert.Equal(0, row.CancellationWindowDays);
        Assert.False(row.IsActive);
    }

    [Fact]
    public async Task The_list_counts_rooms_that_are_not_deleted()
    {
        var hotel = await CatalogData.HotelAsync(Database, "Grand");
        var type = await CatalogData.TypeAsync(Database);
        await CatalogData.RoomAsync(Database, hotel, type, "A");
        await CatalogData.RoomAsync(Database, hotel, type, "B", deleted: true);

        var row = Assert.Single(await Service().ListAsync(CatalogData.Admin, Token));

        Assert.Equal(1, row.RoomCount);
    }

    [Theory]
    [InlineData("", "name")]
    [InlineData("   ", "name")]
    public async Task A_blank_name_is_refused(string name, string field)
    {
        var failure = await RefusedAsync(() => Service().SaveAsync(CatalogData.Admin, null, Input(name), null, Token));

        AssertField(failure, field);
    }

    [Fact]
    public async Task A_name_over_200_characters_is_refused_and_200_is_kept()
    {
        var service = Service();

        AssertField(await RefusedAsync(() => service.SaveAsync(CatalogData.Admin, null, Input(new string('x', 201)),
            null, Token)), "name");
        var saved = await service.SaveAsync(CatalogData.Admin, null, Input(new string('x', 200)), null, Token);
        Assert.Equal(200, saved.Name.Length);
    }

    [Theory]
    [InlineData("Nowhere/Land", 10, 2, "timeZone")]
    [InlineData("", 10, 2, "timeZone")]
    [InlineData("Europe/London", -0.01, 2, "taxPercent")]
    [InlineData("Europe/London", 100.01, 2, "taxPercent")]
    [InlineData("Europe/London", 10.123, 2, "taxPercent")]
    [InlineData("Europe/London", 10, -1, "cancellationWindowDays")]
    [InlineData("Europe/London", 10, 366, "cancellationWindowDays")]
    public async Task Out_of_range_details_are_refused_with_the_field(string zone, double tax, int window, string field)
    {
        var failure = await RefusedAsync(() => Service().SaveAsync(CatalogData.Admin, null,
            Input(zone: zone, tax: (decimal)tax, window: window), null, Token));

        AssertField(failure, field);
        await using var db = Database.Context();
        Assert.Empty(await db.Hotels.ToListAsync(Token));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 365)]
    public async Task The_limits_themselves_are_allowed(double tax, int window)
    {
        var saved = await Service().SaveAsync(CatalogData.Admin, null, Input(tax: (decimal)tax, window: window), null, Token);

        Assert.Equal((decimal)tax, saved.TaxPercent);
        Assert.Equal(window, saved.CancellationWindowDays);
    }

    [Fact]
    public async Task A_blank_address_is_refused()
    {
        var input = Input() with { Address = " " };

        AssertField(await RefusedAsync(() => Service().SaveAsync(CatalogData.Admin, null, input, null, Token)), "address");
    }

    [Fact]
    public async Task One_refusal_names_every_bad_field()
    {
        var input = new HotelInput("", "", "Nowhere/Land", 500, 999, true);

        var failure = await RefusedAsync(() => Service().SaveAsync(CatalogData.Admin, null, input, null, Token));

        Assert.Equal(5, failure.Errors!.Count);
    }

    [Theory]
    [InlineData("grand")]
    [InlineData("  GRAND  ")]
    public async Task A_duplicate_name_is_a_field_error_ignoring_case_and_outer_spaces(string name)
    {
        var service = Service();
        await service.SaveAsync(CatalogData.Admin, null, Input("Grand"), null, Token);

        AssertField(await RefusedAsync(() => service.SaveAsync(CatalogData.Admin, null, Input(name), null, Token)), "name");
    }

    [Fact]
    public async Task Saving_a_hotel_under_its_own_name_is_not_a_duplicate()
    {
        var service = Service();
        var saved = await service.SaveAsync(CatalogData.Admin, null, Input("Grand"), null, Token);

        var again = await service.SaveAsync(CatalogData.Admin, saved.Id, Input("GRAND", tax: 5), saved.Version, Token);

        Assert.Equal("GRAND", again.Name);
    }

    [Fact]
    public async Task A_duplicate_created_by_a_parallel_request_after_the_check_is_still_a_field_error()
    {
        // The other request commits after this one has checked the name and before it saves.
        var racer = new BeforeSave(async () => await Service().SaveAsync(CatalogData.Admin, null, Input("Grand"), null, Token));

        var failure = await RefusedAsync(() => Service(racer).SaveAsync(CatalogData.Admin, null, Input("grand"), null, Token));

        AssertField(failure, "name");
        await using var db = Database.Context();
        Assert.Single(await db.Hotels.ToListAsync(Token));
    }

    [Fact]
    public async Task Parallel_creations_of_one_name_make_one_hotel_and_field_errors_for_the_rest()
    {
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            try
            {
                await Service().SaveAsync(CatalogData.Admin, null, Input("Grand"), null, Token);
                return (AppException?)null;
            }
            catch (AppException failure)
            {
                return failure;
            }
        }));

        Assert.Single(outcomes, o => o is null);
        Assert.All(outcomes.OfType<AppException>(), failure => AssertField(failure, "name"));
    }

    [Fact]
    public async Task A_stale_version_is_refused_and_the_first_change_is_kept()
    {
        var service = Service();
        var opened = await service.SaveAsync(CatalogData.Admin, null, Input("Grand"), null, Token);
        await service.SaveAsync(CatalogData.Admin, opened.Id, Input("First", tax: 1), opened.Version, Token);

        var failure = await RefusedAsync(() => service.SaveAsync(CatalogData.Admin, opened.Id, Input("Second", tax: 2),
            opened.Version, Token));

        Assert.Equal(ErrorCodes.NotAllowed, failure.Code);
        Assert.Contains("changed since you opened it", failure.Message);
        Assert.Equal("First", (await service.GetAsync(CatalogData.Admin, opened.Id, Token)).Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not base64!")]
    public async Task An_edit_without_a_readable_version_is_refused(string? version)
    {
        var service = Service();
        var saved = await service.SaveAsync(CatalogData.Admin, null, Input(), null, Token);

        var failure = await RefusedAsync(() => service.SaveAsync(CatalogData.Admin, saved.Id, Input("Other"), version, Token));

        Assert.Equal(ErrorCodes.NotAllowed, failure.Code);
    }

    [Fact]
    public async Task An_unknown_hotel_is_not_found()
    {
        var service = Service();

        Assert.Equal(ErrorCodes.NotFound,
            (await RefusedAsync(() => service.GetAsync(CatalogData.Admin, 99, Token))).Code);
        Assert.Equal(ErrorCodes.NotFound,
            (await RefusedAsync(() => service.SaveAsync(CatalogData.Admin, 99, Input(), "AAAA", Token))).Code);
    }

    [Fact]
    public async Task Only_an_admin_manages_hotels_and_a_developer_may_list_the_options()
    {
        var service = Service();
        var hotel = await service.SaveAsync(CatalogData.Admin, null, Input(), null, Token);

        foreach (var person in new[] { CatalogData.Developer, CatalogData.Guest })
        {
            Assert.Equal(ErrorCodes.Forbidden, (await RefusedAsync(() => service.ListAsync(person, Token))).Code);
            Assert.Equal(ErrorCodes.Forbidden, (await RefusedAsync(() => service.GetAsync(person, hotel.Id, Token))).Code);
            Assert.Equal(ErrorCodes.Forbidden,
                (await RefusedAsync(() => service.SaveAsync(person, null, Input("Other"), null, Token))).Code);
        }

        Assert.Equal("Grand", Assert.Single(await service.ListOptionsAsync(CatalogData.Developer, Token)).Name);
        Assert.Single(await service.ListOptionsAsync(CatalogData.Admin, Token));
        Assert.Equal(ErrorCodes.Forbidden,
            (await RefusedAsync(() => service.ListOptionsAsync(CatalogData.Guest, Token))).Code);
    }

    [Fact]
    public async Task The_options_include_inactive_hotels_because_their_rooms_stay_in_the_admin_list()
    {
        await CatalogData.HotelAsync(Database, "Open");
        await CatalogData.HotelAsync(Database, "Closed", active: false);

        var options = await Service().ListOptionsAsync(CatalogData.Admin, Token);

        Assert.Equal(["Closed", "Open"], options.Select(o => o.Name));
    }

    [Fact]
    public void The_time_zones_are_labelled_with_their_offset()
    {
        var zones = Service().TimeZones();

        var london = Assert.Single(zones, z => z.Id == "Europe/London");
        Assert.StartsWith("Europe/London (UTC", london.Label);
        Assert.Contains(zones, z => z.Id == "Etc/UTC");
    }
}
