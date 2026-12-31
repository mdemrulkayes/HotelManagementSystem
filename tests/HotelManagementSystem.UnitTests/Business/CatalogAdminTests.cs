using Business.Catalog;
using Business.Shared;
using Common.Contracts.Shared;
using Microsoft.EntityFrameworkCore;

namespace HotelManagementSystem.UnitTests.Business;

public sealed class CatalogAdminTests : IAsyncLifetime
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

    private CatalogAdminService Service(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
        new(Database.Factory(interceptors));

    public static TheoryData<CatalogKind> Kinds => new() { CatalogKind.RoomType, CatalogKind.Amenity };

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task An_admin_adds_renames_lists_and_deletes(CatalogKind kind)
    {
        var service = Service();

        var added = await service.SaveAsync(CatalogData.Admin, kind, null, "  Sea view ", Token);
        Assert.Equal("Sea view", added.Name);
        var renamed = await service.SaveAsync(CatalogData.Admin, kind, added.Id, "Garden view", Token);
        Assert.Equal(added.Id, renamed.Id);
        Assert.Equal("Garden view", Assert.Single(await service.ListAsync(CatalogData.Developer, kind, Token)).Name);

        await service.DeleteAsync(CatalogData.Admin, kind, added.Id, Token);
        Assert.Empty(await service.ListAsync(CatalogData.Admin, kind, Token));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_blank_or_too_long_name_is_a_field_error(CatalogKind kind)
    {
        var service = Service();

        foreach (var name in new[] { "", "   ", new string('x', 101) })
        {
            var failure = await Assert.ThrowsAsync<AppException>(
                () => service.SaveAsync(CatalogData.Admin, kind, null, name, Token));
            Assert.Equal(ErrorCodes.ValidationFailed, failure.Code);
            Assert.Contains("name", failure.Errors!.Keys);
        }

        Assert.Empty(await service.ListAsync(CatalogData.Admin, kind, Token));
        Assert.Equal(100, (await service.SaveAsync(CatalogData.Admin, kind, null, new string('x', 100), Token)).Name.Length);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_duplicate_name_is_refused_ignoring_case_and_outer_spaces_but_not_for_itself(CatalogKind kind)
    {
        var service = Service();
        var first = await service.SaveAsync(CatalogData.Admin, kind, null, "Sea view", Token);

        var failure = await Assert.ThrowsAsync<AppException>(
            () => service.SaveAsync(CatalogData.Admin, kind, null, " SEA VIEW ", Token));
        Assert.Contains("name", failure.Errors!.Keys);

        Assert.Equal("SEA VIEW", (await service.SaveAsync(CatalogData.Admin, kind, first.Id, " SEA VIEW ", Token)).Name);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Parallel_additions_of_one_name_make_one_row_and_field_errors_for_the_rest(CatalogKind kind)
    {
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            try
            {
                await Service().SaveAsync(CatalogData.Admin, kind, null, "Pool", Token);
                return (AppException?)null;
            }
            catch (AppException failure)
            {
                return failure;
            }
        }));

        Assert.Single(outcomes, o => o is null);
        Assert.All(outcomes.OfType<AppException>(), f => Assert.Contains("name", f.Errors!.Keys));
        Assert.Single(await Service().ListAsync(CatalogData.Admin, kind, Token));
    }

    [Fact]
    public async Task A_name_taken_after_the_check_by_a_parallel_request_is_still_a_field_error()
    {
        var racer = new BeforeSave(() => Service().SaveAsync(CatalogData.Admin, CatalogKind.Amenity, null, "Pool", Token));

        var failure = await Assert.ThrowsAsync<AppException>(
            () => Service(racer).SaveAsync(CatalogData.Admin, CatalogKind.Amenity, null, "pool", Token));

        Assert.Contains("name", failure.Errors!.Keys);
    }

    [Fact]
    public async Task A_type_used_by_any_room_cannot_be_deleted_even_when_the_room_is_deleted()
    {
        var hotel = await CatalogData.HotelAsync(Database);
        var type = await CatalogData.TypeAsync(Database, "Suite");
        await CatalogData.RoomAsync(Database, hotel, type, deleted: true);
        var service = Service();

        var failure = await Assert.ThrowsAsync<AppException>(
            () => service.DeleteAsync(CatalogData.Admin, CatalogKind.RoomType, type.Id, Token));

        Assert.Equal(ErrorCodes.NotAllowed, failure.Code);
        Assert.Equal(1, Assert.Single(await service.ListAsync(CatalogData.Admin, CatalogKind.RoomType, Token)).RoomCount);
    }

    [Fact]
    public async Task An_amenity_used_by_a_room_cannot_be_deleted()
    {
        var hotel = await CatalogData.HotelAsync(Database);
        var type = await CatalogData.TypeAsync(Database);
        var amenity = await CatalogData.AmenityAsync(Database, "Pool");
        await CatalogData.RoomAsync(Database, hotel, type, amenityIds: [amenity.Id]);
        var service = Service();

        var failure = await Assert.ThrowsAsync<AppException>(
            () => service.DeleteAsync(CatalogData.Admin, CatalogKind.Amenity, amenity.Id, Token));

        Assert.Equal(ErrorCodes.NotAllowed, failure.Code);
        await using var db = Database.Context();
        Assert.Single(await db.Amenities.ToListAsync(Token));
    }

    [Fact]
    public async Task A_room_that_takes_the_type_after_the_check_still_stops_the_delete()
    {
        var hotel = await CatalogData.HotelAsync(Database);
        var type = await CatalogData.TypeAsync(Database, "Suite");
        var racer = new BeforeSave(() => CatalogData.RoomAsync(Database, hotel, type));

        var failure = await Assert.ThrowsAsync<AppException>(
            () => Service(racer).DeleteAsync(CatalogData.Admin, CatalogKind.RoomType, type.Id, Token));

        Assert.Equal(ErrorCodes.NotAllowed, failure.Code);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task An_unknown_row_is_not_found(CatalogKind kind)
    {
        var service = Service();

        Assert.Equal(ErrorCodes.NotFound, (await Assert.ThrowsAsync<AppException>(
            () => service.DeleteAsync(CatalogData.Admin, kind, 99, Token))).Code);
        Assert.Equal(ErrorCodes.NotFound, (await Assert.ThrowsAsync<AppException>(
            () => service.SaveAsync(CatalogData.Admin, kind, 99, "X", Token))).Code);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_developer_may_list_but_not_change_and_a_guest_may_do_neither(CatalogKind kind)
    {
        var service = Service();
        var row = await service.SaveAsync(CatalogData.Admin, kind, null, "Sea view", Token);

        Assert.Single(await service.ListAsync(CatalogData.Developer, kind, Token));
        foreach (var person in new[] { CatalogData.Developer, CatalogData.Guest })
        {
            Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(
                () => service.SaveAsync(person, kind, null, "X", Token))).Code);
            Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(
                () => service.DeleteAsync(person, kind, row.Id, Token))).Code);
        }

        Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(
            () => service.ListAsync(CatalogData.Guest, kind, Token))).Code);
    }
}
