using Business.Rooms;
using Business.Shared;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HotelManagementSystem.UnitTests.Business;

public sealed class RoomAdminTests : IAsyncLifetime
{
    private SqlDatabase? _database;
    private CatalogData.Images? _images;
    private readonly ControlledTime _time = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
    private Hotel _hotel = null!;
    private RoomType _type = null!;
    private Amenity _pool = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SqlDatabase Database => _database!;

    public async ValueTask InitializeAsync()
    {
        _database = await SqlDatabase.CreateAsync();
        _images = new CatalogData.Images(_database);
        _hotel = await CatalogData.HotelAsync(Database, "Grand");
        _type = await CatalogData.TypeAsync(Database, "Standard");
        _pool = await CatalogData.AmenityAsync(Database, "Pool");
    }

    public async ValueTask DisposeAsync()
    {
        _images?.Dispose();
        if (_database is not null)
            await _database.DisposeAsync();
    }

    private RoomAdminService Service(params IInterceptor[] interceptors) => new(Database.Factory(interceptors),
        new RoomLock(Database.Factory(), _time), _images!.Store, _time,
        Microsoft.Extensions.Logging.Abstractions.NullLogger<RoomAdminService>.Instance);

    private RoomInput Input(string name = "Sea view", int? hotelId = null, string[]? files = null,
        int[]? amenities = null, decimal rate = 120.50m, int occupancy = 2, decimal size = 300, string details = "Nice",
        int? typeId = null) =>
        new(hotelId ?? _hotel.Id, name, typeId ?? _type.Id, amenities ?? [], occupancy, rate, size, details,
            files ?? [_images!.AddFile()]);

    private static async Task<AppException> RefusedAsync(Func<Task> action) =>
        await Assert.ThrowsAsync<AppException>(action);

    private static void AssertField(AppException failure, string field)
    {
        Assert.Equal(ErrorCodes.ValidationFailed, failure.Code);
        Assert.True(failure.Errors?.ContainsKey(field) == true,
            $"No error for {field}: {string.Join(',', failure.Errors?.Keys ?? [])}");
    }

    private async Task<int> CountRoomsAsync()
    {
        await using var db = Database.Context();
        return await db.HotelRooms.CountAsync(Token);
    }

    [Fact]
    public async Task An_admin_creates_a_room_with_amenities_and_photos_in_order_and_it_reads_back()
    {
        var (first, second) = (_images!.AddFile(), _images.AddFile("second.jpg", CatalogData.Images.Jpeg));
        var service = Service();

        var id = await service.SaveAsync(CatalogData.Admin, null,
            Input("  Sea view ", files: [second, first], amenities: [_pool.Id], details: " Nice room "), null, Token);

        var edit = await service.GetAsync(CatalogData.Admin, id, Token);
        Assert.Equal("Sea view", edit.Name);
        Assert.Equal(_hotel.Id, edit.HotelId);
        Assert.Equal(_type.Id, edit.TypeId);
        Assert.Equal([_pool.Id], edit.AmenityIds);
        Assert.Equal(2, edit.Occupancy);
        Assert.Equal(120.50m, edit.NightlyRate);
        Assert.Equal(300m, edit.SizeSqFt);
        Assert.Equal("Nice room", edit.Details);
        Assert.Equal([second, first], edit.Images.Select(i => i.FileName));
        Assert.StartsWith("http://img.example.test:5101/images/", edit.Images[0].Url);
        Assert.False(edit.HasBookings);
        Assert.NotEmpty(edit.Version);

        await using var db = Database.Context();
        var room = await db.HotelRooms.SingleAsync(r => r.Id == id, Token);
        Assert.Equal("admin-1", room.CreatedBy);
        Assert.Equal("SEA VIEW", room.NormalizedName);
        Assert.Equal(_time.GetUtcNow().UtcDateTime, room.CreatedDate);
    }

    [Fact]
    public async Task A_developer_may_manage_rooms_and_a_guest_may_not()
    {
        var service = Service();
        var id = await service.SaveAsync(CatalogData.Developer, null, Input(), null, Token);

        Assert.Single((await service.ListAsync(CatalogData.Developer, new(null, null, RoomSort.Name, false, 1), Token)).Items);
        foreach (var call in new Func<Task>[]
        {
            () => service.ListAsync(CatalogData.Guest, new(null, null, RoomSort.Name, false, 1), Token),
            () => service.GetAsync(CatalogData.Guest, id, Token),
            () => service.SaveAsync(CatalogData.Guest, null, Input("X"), null, Token),
            () => service.SetActiveAsync(CatalogData.Guest, id, false, "AAAA", Token),
            () => service.DeleteAsync(CatalogData.Guest, id, "AAAA", Token),
        })
        {
            Assert.Equal(ErrorCodes.Forbidden, (await RefusedAsync(call)).Code);
        }
    }

    [Fact]
    public async Task A_bad_room_is_refused_with_every_field_named_and_nothing_changes()
    {
        var input = new RoomInput(0, "", 0, [999], 0, 0, 0, "", []);

        var failure = await RefusedAsync(() => Service().SaveAsync(CatalogData.Admin, null, input, null, Token));

        Assert.Equal(["amenityIds", "details", "hotelId", "images", "name", "nightlyRate", "occupancy", "sizeSqFt", "typeId"],
            failure.Errors!.Keys.Order());
        Assert.Equal(0, await CountRoomsAsync());
    }

    [Theory]
    [InlineData(0, "nightlyRate")]
    [InlineData(-1, "nightlyRate")]
    [InlineData(10.005, "nightlyRate")]
    public async Task A_rate_must_be_above_zero_with_at_most_two_decimals(double rate, string field) =>
        AssertField(await RefusedAsync(() => Service().SaveAsync(CatalogData.Admin, null,
            Input(rate: (decimal)rate), null, Token)), field);

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Occupancy_and_size_must_be_above_zero(int value)
    {
        AssertField(await RefusedAsync(() => Service().SaveAsync(CatalogData.Admin, null,
            Input(occupancy: value), null, Token)), "occupancy");
        AssertField(await RefusedAsync(() => Service().SaveAsync(CatalogData.Admin, null,
            Input(size: value), null, Token)), "sizeSqFt");
    }

    [Fact]
    public async Task Name_and_details_have_limits_of_200_and_4000_characters()
    {
        var service = Service();

        AssertField(await RefusedAsync(() => service.SaveAsync(CatalogData.Admin, null,
            Input(new string('n', 201)), null, Token)), "name");
        AssertField(await RefusedAsync(() => service.SaveAsync(CatalogData.Admin, null,
            Input(details: new string('d', 4001)), null, Token)), "details");

        var id = await service.SaveAsync(CatalogData.Admin, null,
            Input(new string('n', 200), details: new string('d', 4000)), null, Token);
        var edit = await service.GetAsync(CatalogData.Admin, id, Token);
        Assert.Equal(200, edit.Name.Length);
        Assert.Equal(4000, edit.Details.Length);
    }

    [Fact]
    public async Task A_room_needs_at_least_one_photo_and_at_most_twenty()
    {
        var service = Service();

        AssertField(await RefusedAsync(() => service.SaveAsync(CatalogData.Admin, null, Input(files: []), null, Token)), "images");
        var many = Enumerable.Range(0, 21).Select(_ => _images!.AddFile()).ToArray();
        AssertField(await RefusedAsync(() => service.SaveAsync(CatalogData.Admin, null, Input(files: many), null, Token)), "images");
    }

    [Theory]
    [InlineData("missing.png")]
    [InlineData("../escape.png")]
    [InlineData("a/b.png")]
    [InlineData("notes.txt")]
    public async Task A_photo_that_was_not_uploaded_is_refused(string name) =>
        AssertField(await RefusedAsync(() => Service().SaveAsync(CatalogData.Admin, null,
            Input(files: [name]), null, Token)), "images");

    [Fact]
    public async Task A_photo_of_another_room_cannot_be_taken()
    {
        var file = _images!.AddFile();
        await CatalogData.RoomAsync(Database, _hotel, _type, "Other", files: [file]);

        AssertField(await RefusedAsync(() => Service().SaveAsync(CatalogData.Admin, null,
            Input(files: [file]), null, Token)), "images");
    }

    [Fact]
    public async Task The_same_name_may_be_used_in_two_hotels_but_not_twice_in_one_ignoring_case_and_spaces()
    {
        var other = await CatalogData.HotelAsync(Database, "Plaza");
        var service = Service();
        await service.SaveAsync(CatalogData.Admin, null, Input("Sea view"), null, Token);

        AssertField(await RefusedAsync(() => service.SaveAsync(CatalogData.Admin, null, Input("  SEA VIEW "), null, Token)), "name");
        await service.SaveAsync(CatalogData.Admin, null, Input("Sea view", other.Id), null, Token);
        Assert.Equal(2, await CountRoomsAsync());
    }

    [Fact]
    public async Task A_deleted_rooms_name_is_free_again()
    {
        var service = Service();
        var id = await service.SaveAsync(CatalogData.Admin, null, Input("Sea view"), null, Token);
        await service.DeleteAsync(CatalogData.Admin, id, (await service.GetAsync(CatalogData.Admin, id, Token)).Version, Token);

        await service.SaveAsync(CatalogData.Admin, null, Input("Sea view"), null, Token);

        Assert.Equal(2, await CountRoomsAsync());
    }

    [Fact]
    public async Task A_room_saved_under_its_own_name_is_not_a_duplicate()
    {
        var service = Service();
        var id = await service.SaveAsync(CatalogData.Admin, null, Input("Sea view"), null, Token);
        var edit = await service.GetAsync(CatalogData.Admin, id, Token);

        await service.SaveAsync(CatalogData.Admin, id, Input("SEA VIEW", files: [.. edit.Images.Select(i => i.FileName)]),
            edit.Version, Token);

        Assert.Equal("SEA VIEW", (await service.GetAsync(CatalogData.Admin, id, Token)).Name);
    }

    [Fact]
    public async Task A_name_taken_by_a_parallel_save_after_the_check_is_still_a_field_error()
    {
        var racer = new BeforeSave(() => CatalogData.RoomAsync(Database, _hotel, _type, "Sea view"));

        var failure = await RefusedAsync(() => Service(racer).SaveAsync(CatalogData.Admin, null, Input("sea view"), null, Token));

        AssertField(failure, "name");
        Assert.Equal(1, await CountRoomsAsync());
    }

    [Fact]
    public async Task Parallel_creations_of_one_name_make_one_room_and_field_errors_for_the_rest()
    {
        var inputs = Enumerable.Range(0, 8).Select(_ => Input("Sea view")).ToList();

        var outcomes = await Task.WhenAll(inputs.Select(async input =>
        {
            try
            {
                await Service().SaveAsync(CatalogData.Admin, null, input, null, Token);
                return (AppException?)null;
            }
            catch (AppException failure)
            {
                return failure;
            }
        }));

        Assert.Single(outcomes, o => o is null);
        Assert.All(outcomes.OfType<AppException>(), f => AssertField(f, "name"));
        Assert.Equal(1, await CountRoomsAsync());
    }

    [Fact]
    public async Task Editing_changes_fields_amenities_and_photos_and_deletes_removed_files_after_the_save()
    {
        var service = Service();
        var (keep, drop) = (_images!.AddFile(), _images.AddFile());
        var id = await service.SaveAsync(CatalogData.Admin, null, Input(files: [keep, drop], amenities: [_pool.Id]), null, Token);
        var wifi = await CatalogData.AmenityAsync(Database, "Wi-Fi");
        var added = _images.AddFile();
        var edit = await service.GetAsync(CatalogData.Admin, id, Token);

        await service.SaveAsync(CatalogData.Developer, id,
            Input("Garden", files: [added, keep], amenities: [wifi.Id], rate: 99, occupancy: 4), edit.Version, Token);

        var after = await service.GetAsync(CatalogData.Admin, id, Token);
        Assert.Equal("Garden", after.Name);
        Assert.Equal([added, keep], after.Images.Select(i => i.FileName));
        Assert.Equal([wifi.Id], after.AmenityIds);
        Assert.Equal(99m, after.NightlyRate);
        Assert.Equal(4, after.Occupancy);
        Assert.NotEqual(edit.Version, after.Version);
        Assert.False(File.Exists(Path.Combine(_images.Root, drop)));
        Assert.True(File.Exists(Path.Combine(_images.Root, keep)));
        Assert.True(File.Exists(Path.Combine(_images.Root, added)));
        await using var db = Database.Context();
        Assert.Equal("dev-1", (await db.HotelRooms.SingleAsync(r => r.Id == id, Token)).UpdatedBy);
    }

    [Fact]
    public async Task Abandoning_an_edit_keeps_the_photos()
    {
        var service = Service();
        var (keep, other) = (_images!.AddFile(), _images.AddFile());
        var id = await service.SaveAsync(CatalogData.Admin, null, Input(files: [keep, other]), null, Token);

        // The page removed a photo from its list but the person left without saving: nothing was called.
        var edit = await service.GetAsync(CatalogData.Admin, id, Token);

        Assert.Equal(2, edit.Images.Count);
        Assert.True(File.Exists(Path.Combine(_images.Root, other)));
    }

    [Fact]
    public async Task A_file_still_used_by_another_row_is_not_deleted_when_removed_from_a_room()
    {
        var service = Service();
        var shared = _images!.AddFile();
        var replacement = _images.AddFile();
        var id = await service.SaveAsync(CatalogData.Admin, null, Input(files: [shared]), null, Token);
        // A legacy row of another room shares the file.
        await using (var db = Database.Context())
        {
            var other = await CatalogData.RoomAsync(Database, _hotel, _type, "Other");
            db.HotelRoomImages.Add(new HotelRoomImage { RoomId = other.Id, FileName = shared });
            await db.SaveChangesAsync(Token);
        }

        var edit = await service.GetAsync(CatalogData.Admin, id, Token);
        await service.SaveAsync(CatalogData.Admin, id, Input(files: [replacement]), edit.Version, Token);

        Assert.True(File.Exists(Path.Combine(_images.Root, shared)));
    }

    [Fact]
    public async Task A_failed_save_changes_nothing_and_the_same_save_can_be_sent_again()
    {
        var service = Service();
        var (keep, drop) = (_images!.AddFile(), _images.AddFile());
        var id = await service.SaveAsync(CatalogData.Admin, null, Input("Old", files: [keep, drop]), null, Token);
        var edit = await service.GetAsync(CatalogData.Admin, id, Token);
        var added = _images.AddFile();
        var change = Input("New", files: [added, keep], amenities: [_pool.Id]);
        var failing = new FailFirstSave();

        await Assert.ThrowsAsync<TimeoutException>(() => Service(failing).SaveAsync(CatalogData.Admin, id, change, edit.Version, Token));

        // Rows are as they were, the new file is still there for the retry, and the removed one was not deleted.
        var unchanged = await service.GetAsync(CatalogData.Admin, id, Token);
        Assert.Equal("Old", unchanged.Name);
        Assert.Equal([keep, drop], unchanged.Images.Select(i => i.FileName));
        Assert.Empty(unchanged.AmenityIds);
        Assert.Equal(edit.Version, unchanged.Version);
        Assert.True(File.Exists(Path.Combine(_images.Root, added)));
        Assert.True(File.Exists(Path.Combine(_images.Root, drop)));

        await service.SaveAsync(CatalogData.Admin, id, change, edit.Version, Token);

        var saved = await service.GetAsync(CatalogData.Admin, id, Token);
        Assert.Equal("New", saved.Name);
        Assert.Equal([added, keep], saved.Images.Select(i => i.FileName));
        Assert.False(File.Exists(Path.Combine(_images.Root, drop)));
    }

    [Fact]
    public async Task A_failed_create_leaves_no_room_and_no_photo_rows_and_can_be_sent_again()
    {
        var file = _images!.AddFile();
        var input = Input("New", files: [file], amenities: [_pool.Id]);

        await Assert.ThrowsAsync<TimeoutException>(() => Service(new FailFirstSave()).SaveAsync(CatalogData.Admin, null, input, null, Token));

        await using (var db = Database.Context())
        {
            Assert.Empty(await db.HotelRooms.ToListAsync(Token));
            Assert.Empty(await db.HotelRoomImages.ToListAsync(Token));
            Assert.Empty(await db.RoomAmenities.ToListAsync(Token));
        }

        var id = await Service().SaveAsync(CatalogData.Admin, null, input, null, Token);
        Assert.Equal([file], (await Service().GetAsync(CatalogData.Admin, id, Token)).Images.Select(i => i.FileName));
    }

    [Fact]
    public async Task The_second_of_two_editors_is_told_the_room_changed_and_the_first_change_is_kept()
    {
        var service = Service();
        var id = await service.SaveAsync(CatalogData.Admin, null, Input("Original"), null, Token);
        var opened = await service.GetAsync(CatalogData.Admin, id, Token);
        var files = opened.Images.Select(i => i.FileName).ToArray();
        await service.SaveAsync(CatalogData.Admin, id, Input("First", files: files), opened.Version, Token);

        var failure = await RefusedAsync(() => service.SaveAsync(CatalogData.Developer, id,
            Input("Second", files: files), opened.Version, Token));

        Assert.Equal(ErrorCodes.NotAllowed, failure.Code);
        Assert.Contains("changed since you opened it", failure.Message);
        Assert.Equal("First", (await service.GetAsync(CatalogData.Admin, id, Token)).Name);
    }

    [Fact]
    public async Task Parallel_edits_from_one_version_let_exactly_one_win()
    {
        var service = Service();
        var id = await service.SaveAsync(CatalogData.Admin, null, Input("Original"), null, Token);
        var opened = await service.GetAsync(CatalogData.Admin, id, Token);
        var files = opened.Images.Select(i => i.FileName).ToArray();

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 6).Select(async i =>
        {
            try
            {
                await Service().SaveAsync(CatalogData.Admin, id, Input($"Edit {i}", files: files), opened.Version, Token);
                return (AppException?)null;
            }
            catch (AppException failure)
            {
                return failure;
            }
        }));

        Assert.Single(outcomes, o => o is null);
        Assert.All(outcomes.OfType<AppException>(), f => Assert.Equal(ErrorCodes.NotAllowed, f.Code));
    }

    [Fact]
    public async Task A_room_without_bookings_moves_to_another_hotel_and_a_name_clash_there_is_a_field_error()
    {
        var other = await CatalogData.HotelAsync(Database, "Plaza");
        var service = Service();
        var id = await service.SaveAsync(CatalogData.Admin, null, Input("Sea view"), null, Token);
        await CatalogData.RoomAsync(Database, other, _type, "Taken");
        var edit = await service.GetAsync(CatalogData.Admin, id, Token);
        var files = edit.Images.Select(i => i.FileName).ToArray();

        AssertField(await RefusedAsync(() => service.SaveAsync(CatalogData.Admin, id,
            Input("taken", other.Id, files), edit.Version, Token)), "name");

        await service.SaveAsync(CatalogData.Admin, id, Input("Sea view", other.Id, files), edit.Version, Token);
        Assert.Equal(other.Id, (await service.GetAsync(CatalogData.Admin, id, Token)).HotelId);
    }

    [Fact]
    public async Task A_room_with_bookings_cannot_move_but_can_be_edited_in_its_hotel()
    {
        var other = await CatalogData.HotelAsync(Database, "Plaza");
        var service = Service();
        var id = await service.SaveAsync(CatalogData.Admin, null, Input("Sea view"), null, Token);
        await CatalogData.BookingAsync(Database, id);
        var edit = await service.GetAsync(CatalogData.Admin, id, Token);
        var files = edit.Images.Select(i => i.FileName).ToArray();
        Assert.True(edit.HasBookings);

        var failure = await RefusedAsync(() => service.SaveAsync(CatalogData.Admin, id,
            Input("Sea view", other.Id, files), edit.Version, Token));

        Assert.Equal(ErrorCodes.NotAllowed, failure.Code);
        Assert.Contains("bookings", failure.Message);
        Assert.Equal(_hotel.Id, (await service.GetAsync(CatalogData.Admin, id, Token)).HotelId);

        await service.SaveAsync(CatalogData.Admin, id, Input("Renamed", files: files), edit.Version, Token);
        Assert.Equal("Renamed", (await service.GetAsync(CatalogData.Admin, id, Token)).Name);
    }

    [Fact]
    public async Task Moving_a_room_waits_for_the_room_lock_and_sees_a_booking_made_under_it()
    {
        var other = await CatalogData.HotelAsync(Database, "Plaza");
        var service = Service();
        var id = await service.SaveAsync(CatalogData.Admin, null, Input("Sea view"), null, Token);
        var edit = await service.GetAsync(CatalogData.Admin, id, Token);
        var files = edit.Images.Select(i => i.FileName).ToArray();
        var entered = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var checkout = new RoomLock(Database.Factory(), _time).RunAsync(id, async (locked, ct) =>
        {
            entered.SetResult();
            await release.Task;
            // A checkout takes the room: a booking row appears under the lock.
            locked.Db.RoomOrderDetails.Add(new RoomOrderDetails
            {
                UserId = "guest-1", StripeSessionId = "cs_1", RoomId = id, Name = "Ann", Email = "a@example.test", TotalCost = 1,
            });
            await locked.Db.SaveChangesAsync(ct);
            return 0;
        }, Token);
        await entered.Task;

        var move = service.SaveAsync(CatalogData.Admin, id, Input("Sea view", other.Id, files), edit.Version, Token);
        await Task.Delay(500, Token);
        Assert.False(move.IsCompleted);

        release.SetResult();
        await checkout;
        var failure = await Assert.ThrowsAsync<AppException>(() => move);

        Assert.Equal(ErrorCodes.NotAllowed, failure.Code);
        Assert.Equal(_hotel.Id, (await service.GetAsync(CatalogData.Admin, id, Token)).HotelId);
    }

    [Fact]
    public async Task Moving_and_checking_out_in_parallel_leave_a_room_that_is_never_moved_with_a_booking()
    {
        for (var round = 0; round < 10; round++)
        {
            var other = await CatalogData.HotelAsync(Database, $"Plaza {round}");
            var service = Service();
            var id = await service.SaveAsync(CatalogData.Admin, null, Input($"Room {round}"), null, Token);
            var edit = await service.GetAsync(CatalogData.Admin, id, Token);
            var files = edit.Images.Select(i => i.FileName).ToArray();

            var move = Task.Run(async () =>
            {
                try
                {
                    await service.SaveAsync(CatalogData.Admin, id, Input($"Room {round}", other.Id, files), edit.Version, Token);
                    return true;
                }
                catch (AppException)
                {
                    return false;
                }
            }, Token);
            var book = Task.Run(() => new RoomLock(Database.Factory(), _time).RunAsync(id, async (locked, ct) =>
            {
                // The checkout reads the hotel under the lock and books it.
                var hotelId = await locked.Db.HotelRooms.Where(r => r.Id == id).Select(r => r.HotelId).SingleAsync(ct);
                locked.Db.RoomOrderDetails.Add(new RoomOrderDetails
                {
                    UserId = "g", StripeSessionId = $"cs_{round}", RoomId = id, Name = "A", Email = "a@e.test", TotalCost = 1,
                });
                await locked.Db.SaveChangesAsync(ct);
                return hotelId;
            }, Token), Token);

            var moved = await move;
            var bookedIn = await book;

            await using var db = Database.Context();
            var finalHotel = await db.HotelRooms.Where(r => r.Id == id).Select(r => r.HotelId).SingleAsync(Token);
            // The booking was made in the hotel the room is in now: a room with a booking never moves afterwards.
            Assert.Equal(finalHotel, bookedIn);
            Assert.Equal(moved ? other.Id : _hotel.Id, finalHotel);
        }
    }

    [Fact]
    public async Task Deactivating_hides_a_room_from_guests_and_keeps_it_in_the_admin_list_until_reactivated()
    {
        var service = Service();
        var id = await service.SaveAsync(CatalogData.Admin, null, Input(), null, Token);
        var version = (await service.GetAsync(CatalogData.Admin, id, Token)).Version;

        await service.SetActiveAsync(CatalogData.Admin, id, false, version, Token);

        var list = await service.ListAsync(CatalogData.Admin, new(null, null, RoomSort.Name, false, 1), Token);
        var row = Assert.Single(list.Items);
        Assert.False(row.IsActive);
        Assert.Empty((await service.ListAsync(CatalogData.Admin, new(null, true, RoomSort.Name, false, 1), Token)).Items);
        Assert.Single((await service.ListAsync(CatalogData.Admin, new(null, false, RoomSort.Name, false, 1), Token)).Items);

        var stale = await RefusedAsync(() => service.SetActiveAsync(CatalogData.Admin, id, true, version, Token));
        Assert.Equal(ErrorCodes.NotAllowed, stale.Code);

        await service.SetActiveAsync(CatalogData.Admin, id, true, row.Version, Token);
        Assert.True(Assert.Single((await service.ListAsync(CatalogData.Admin, new(null, null, RoomSort.Name, false, 1), Token)).Items).IsActive);
    }

    [Fact]
    public async Task Deleting_removes_a_room_from_the_list_keeps_its_bookings_and_needs_the_current_version()
    {
        var service = Service();
        var id = await service.SaveAsync(CatalogData.Admin, null, Input(), null, Token);
        await CatalogData.BookingAsync(Database, id);
        var version = (await service.GetAsync(CatalogData.Admin, id, Token)).Version;

        var stale = await RefusedAsync(() => service.DeleteAsync(CatalogData.Admin, id, "AAAAAAAAB9E=", Token));
        Assert.Equal(ErrorCodes.NotAllowed, stale.Code);
        Assert.Single((await service.ListAsync(CatalogData.Admin, new(null, null, RoomSort.Name, false, 1), Token)).Items);

        await service.DeleteAsync(CatalogData.Admin, id, version, Token);

        Assert.Empty((await service.ListAsync(CatalogData.Admin, new(null, null, RoomSort.Name, false, 1), Token)).Items);
        Assert.Equal(ErrorCodes.NotFound, (await RefusedAsync(() => service.GetAsync(CatalogData.Admin, id, Token))).Code);
        Assert.Equal(ErrorCodes.NotFound,
            (await RefusedAsync(() => service.DeleteAsync(CatalogData.Admin, id, version, Token))).Code);
        await using var db = Database.Context();
        var room = await db.HotelRooms.SingleAsync(r => r.Id == id, Token);
        Assert.True(room.IsDeleted);
        Assert.Equal("admin-1", room.DeletedBy);
        Assert.Equal(1, await db.RoomOrderDetails.CountAsync(o => o.RoomId == id, Token));
    }

    [Fact]
    public async Task The_list_filters_sorts_pages_and_names_the_creator()
    {
        var other = await CatalogData.HotelAsync(Database, "Aardvark Inn");
        await using (var db = Database.Context())
        {
            db.Users.Add(new ApplicationUser { Id = "admin-1", UserName = "a", Name = "Ann Admin" });
            await db.SaveChangesAsync(Token);
        }

        var service = Service();
        await CatalogData.RoomAsync(Database, _hotel, _type, "B", 300);
        await CatalogData.RoomAsync(Database, _hotel, _type, "A", 100, files: [_images!.AddFile()]);
        await CatalogData.RoomAsync(Database, other, _type, "C", 200);
        await CatalogData.RoomAsync(Database, other, _type, "Gone", deleted: true);

        async Task<string[]> Names(RoomSort sort, bool desc, int? hotelId = null, int page = 1) =>
            [.. (await service.ListAsync(CatalogData.Admin, new(hotelId, null, sort, desc, page), Token)).Items.Select(r => r.Name)];

        Assert.Equal(["A", "B", "C"], await Names(RoomSort.Name, false));
        Assert.Equal(["C", "B", "A"], await Names(RoomSort.Name, true));
        Assert.Equal(["C", "A", "B"], await Names(RoomSort.Hotel, false));
        Assert.Equal(["A", "B", "C"], await Names(RoomSort.Hotel, true));
        Assert.Equal(["A", "C", "B"], await Names(RoomSort.Rate, false));
        Assert.Equal(["B", "C", "A"], await Names(RoomSort.Rate, true));
        Assert.Equal(["C"], await Names(RoomSort.Name, false, other.Id));

        var all = await service.ListAsync(CatalogData.Admin, new(null, null, RoomSort.Name, false, 1), Token);
        Assert.Equal(3, all.TotalCount);
        Assert.Equal(25, all.PageSize);
        var a = all.Items[0];
        Assert.Equal("Ann Admin", a.CreatedBy);
        Assert.NotNull(a.ImageUrl);
        Assert.Equal("Grand", a.HotelName);
        Assert.Equal("Standard", a.TypeName);
        Assert.Equal(DateTimeKind.Utc, a.CreatedAt.Kind);
        Assert.Empty(await Names(RoomSort.Name, false, page: 2));
        await Assert.ThrowsAsync<AppException>(() => service.ListAsync(CatalogData.Admin, new(null, null, RoomSort.Name, false, 0), Token));
    }

    [Fact]
    public async Task An_unknown_or_deleted_room_is_not_found_everywhere()
    {
        var service = Service();

        foreach (var call in new Func<Task>[]
        {
            () => service.GetAsync(CatalogData.Admin, 99, Token),
            () => service.SaveAsync(CatalogData.Admin, 99, Input(), "AAAA", Token),
            () => service.SetActiveAsync(CatalogData.Admin, 99, true, "AAAA", Token),
            () => service.DeleteAsync(CatalogData.Admin, 99, "AAAA", Token),
        })
        {
            Assert.Equal(ErrorCodes.NotFound, (await RefusedAsync(call)).Code);
        }
    }
}
