using Business.Catalog;
using Business.Rooms;
using Business.Shared;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;
using DataAccess.Data;

namespace HotelManagementSystem.UnitTests.Business;

public sealed class RoomSearchTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 20, 0, 0, TimeSpan.Zero);

    private SqlDatabase? _database;
    private CatalogData.Images? _images;
    private ControlledTime _time = new(Now);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SqlDatabase Database => _database!;

    public async ValueTask InitializeAsync()
    {
        _database = await SqlDatabase.CreateAsync();
        _images = new CatalogData.Images(_database);
    }

    public async ValueTask DisposeAsync()
    {
        _images?.Dispose();
        if (_database is not null)
            await _database.DisposeAsync();
    }

    private SearchRooms Search() => new(Database.Factory(), new HotelClock(_time), _images!.Store, _time);

    private GetRoom Get() => new(Database.Factory(), new HotelClock(_time), _images!.Store);

    /// <summary>A valid search of one night from 1 July for one guest, unless the test says otherwise.</summary>
    private static RoomSearch Query(int? hotelId = null, int? typeId = null, int[]? amenities = null, int? guests = null,
        decimal? maxRate = null, int page = 1, DateOnly? checkIn = null, DateOnly? checkOut = null,
        bool omitDates = false)
    {
        if (!omitDates && checkIn is null && checkOut is null)
            (checkIn, checkOut) = (new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 2));
        return new(checkIn, checkOut, guests ?? 1, hotelId, typeId, amenities, maxRate, page);
    }

    private async Task<(Hotel Hotel, RoomType Type)> BaseAsync(string hotelName = "Grand", string zone = "Etc/UTC",
        decimal tax = 10)
    {
        var hotel = await CatalogData.HotelAsync(Database, hotelName, zone, tax);
        var type = await CatalogData.TypeAsync(Database, hotelName + " type");
        return (hotel, type);
    }

    [Fact]
    public async Task Rooms_come_with_their_hotel_type_amenities_image_and_price_for_one_night()
    {
        var (hotel, type) = await BaseAsync(tax: 12.5m);
        var pool = await CatalogData.AmenityAsync(Database, "Pool");
        var wifi = await CatalogData.AmenityAsync(Database, "Wi-Fi");
        var file = _images!.AddFile();
        var room = await CatalogData.RoomAsync(Database, hotel, type, "Sea view", 99.99m, 3,
            files: [file], amenityIds: [wifi.Id, pool.Id]);

        var result = await Search().HandleAsync(Query(), Token);

        var summary = Assert.Single(result.Rooms.Items);
        Assert.True(result.AnyRoomsExist);
        Assert.Equal(room.Id, summary.RoomId);
        Assert.Equal("Sea view", summary.Name);
        Assert.Equal("Grand", summary.HotelName);
        Assert.Equal(hotel.Id, summary.HotelId);
        Assert.Equal("Grand type", summary.TypeName);
        Assert.Equal(["Pool", "Wi-Fi"], summary.Amenities);
        Assert.Equal(3, summary.Occupancy);
        Assert.Equal($"http://img.example.test:5101/images/{file}", summary.ImageUrl);
        Assert.Equal(1, summary.Nights);
        Assert.Equal(99.99m, summary.NightlyRate);
        Assert.Equal(99.99m, summary.Subtotal);
        Assert.Equal(12.5m, summary.TaxPercent);
        Assert.Equal(12.50m, summary.Tax);
        Assert.Equal(112.49m, summary.Total);
        Assert.Equal("USD", summary.Currency);
        Assert.Null(summary.AverageRating);
        Assert.Equal(0, summary.ReviewCount);
    }

    [Fact]
    public async Task Dates_set_the_number_of_nights_and_the_price()
    {
        var (hotel, type) = await BaseAsync(tax: 10);
        await CatalogData.RoomAsync(Database, hotel, type, rate: 100);

        var result = await Search().HandleAsync(
            Query(checkIn: new DateOnly(2026, 7, 1), checkOut: new DateOnly(2026, 7, 4)), Token);

        var summary = Assert.Single(result.Rooms.Items);
        Assert.Equal(3, summary.Nights);
        Assert.Equal(300m, summary.Subtotal);
        Assert.Equal(30m, summary.Tax);
        Assert.Equal(330m, summary.Total);
    }

    [Fact]
    public async Task A_room_without_a_photo_has_no_image_address()
    {
        var (hotel, type) = await BaseAsync();
        await CatalogData.RoomAsync(Database, hotel, type);

        Assert.Null(Assert.Single((await Search().HandleAsync(Query(), Token)).Rooms.Items).ImageUrl);
    }

    [Fact]
    public async Task Rooms_are_ordered_by_rate_then_name()
    {
        var (hotel, type) = await BaseAsync();
        await CatalogData.RoomAsync(Database, hotel, type, "B", 100);
        await CatalogData.RoomAsync(Database, hotel, type, "A", 100);
        await CatalogData.RoomAsync(Database, hotel, type, "C", 50);

        var result = await Search().HandleAsync(Query(), Token);

        Assert.Equal(["C", "A", "B"], result.Rooms.Items.Select(r => r.Name));
    }

    [Fact]
    public async Task Rooms_that_cannot_be_offered_are_left_out_and_do_not_count_as_existing()
    {
        var (hotel, type) = await BaseAsync();
        var closed = await CatalogData.HotelAsync(Database, "Closed", active: false);
        await CatalogData.RoomAsync(Database, hotel, type, "Off", active: false);
        await CatalogData.RoomAsync(Database, hotel, type, "Gone", deleted: true);
        await CatalogData.RoomAsync(Database, closed, type, "In closed hotel");

        var none = await Search().HandleAsync(Query(), Token);
        Assert.Empty(none.Rooms.Items);
        Assert.False(none.AnyRoomsExist);

        await CatalogData.RoomAsync(Database, hotel, type, "On");
        Assert.Equal(["On"], (await Search().HandleAsync(Query(), Token)).Rooms.Items.Select(r => r.Name));
    }

    [Fact]
    public async Task Filters_narrow_by_hotel_type_guests_and_rate_and_AnyRoomsExist_ignores_them()
    {
        var (grand, suite) = await BaseAsync("Grand");
        var (small, single) = await BaseAsync("Small");
        await CatalogData.RoomAsync(Database, grand, suite, "G1", 200, 4);
        await CatalogData.RoomAsync(Database, grand, suite, "G2", 100, 2);
        await CatalogData.RoomAsync(Database, small, single, "S1", 100, 2);

        Assert.Equal(["G2", "S1", "G1"], (await Search().HandleAsync(Query(), Token)).Rooms.Items.Select(r => r.Name));
        Assert.Equal(["G2", "G1"], (await Search().HandleAsync(Query(hotelId: grand.Id), Token)).Rooms.Items.Select(r => r.Name));
        Assert.Equal(["S1"], (await Search().HandleAsync(Query(typeId: single.Id), Token)).Rooms.Items.Select(r => r.Name));
        Assert.Equal(["G1"], (await Search().HandleAsync(Query(guests: 3), Token)).Rooms.Items.Select(r => r.Name));
        Assert.Equal(["G2", "S1"], (await Search().HandleAsync(Query(maxRate: 100), Token)).Rooms.Items.Select(r => r.Name));

        var nothing = await Search().HandleAsync(Query(guests: 9, maxRate: 10), Token);
        Assert.Empty(nothing.Rooms.Items);
        Assert.True(nothing.AnyRoomsExist);
        Assert.Equal(0, nothing.Rooms.TotalCount);
    }

    [Fact]
    public async Task A_room_must_have_every_selected_amenity()
    {
        var (hotel, type) = await BaseAsync();
        var pool = await CatalogData.AmenityAsync(Database, "Pool");
        var wifi = await CatalogData.AmenityAsync(Database, "Wi-Fi");
        await CatalogData.RoomAsync(Database, hotel, type, "Both", amenityIds: [pool.Id, wifi.Id]);
        await CatalogData.RoomAsync(Database, hotel, type, "Pool only", amenityIds: [pool.Id]);
        await CatalogData.RoomAsync(Database, hotel, type, "None");

        Assert.Equal(["Both"], (await Search().HandleAsync(Query(amenities: [pool.Id, wifi.Id]), Token)).Rooms.Items.Select(r => r.Name));
        Assert.Equal(["Both", "Pool only"],
            (await Search().HandleAsync(Query(amenities: [pool.Id]), Token)).Rooms.Items.Select(r => r.Name).Order());
        Assert.Equal(3, (await Search().HandleAsync(Query(amenities: []), Token)).Rooms.TotalCount);
        Assert.Equal(["Both"], (await Search().HandleAsync(Query(amenities: [pool.Id, pool.Id, wifi.Id]), Token))
            .Rooms.Items.Select(r => r.Name));
    }

    [Fact]
    public async Task Too_many_amenities_are_refused_before_the_database_is_asked()
    {
        var error = await Assert.ThrowsAsync<AppException>(
            () => Search().HandleAsync(Query(amenities: [.. Enumerable.Range(1, SearchRooms.MaxAmenities + 1)]), Token));

        Assert.Contains("amenityIds", error.Errors!.Keys);
        Assert.Empty((await Search().HandleAsync(Query(amenities: [.. Enumerable.Range(1, SearchRooms.MaxAmenities)]), Token))
            .Rooms.Items);
    }

    [Fact]
    public async Task Rooms_come_fifty_to_a_page_and_a_page_past_the_end_is_empty()
    {
        var (hotel, type) = await BaseAsync();
        await using (var db = Database.Context())
        {
            for (var i = 0; i < 55; i++)
                db.HotelRooms.Add(new HotelRoom
                {
                    Name = $"R{i:D2}", NormalizedName = $"R{i:D2}", HotelId = hotel.Id, RoomTypeId = type.Id,
                    RegularRate = 50 + i, Occupancy = 2, SqrFt = 1, Details = "d",
                });
            await db.SaveChangesAsync(Token);
        }

        var first = await Search().HandleAsync(Query(), Token);
        var second = await Search().HandleAsync(Query(page: 2), Token);
        var third = await Search().HandleAsync(Query(page: 3), Token);
        Assert.Empty((await Search().HandleAsync(Query(page: int.MaxValue), Token)).Rooms.Items);

        Assert.Equal(50, first.Rooms.Items.Count);
        Assert.Equal(55, first.Rooms.TotalCount);
        Assert.Equal(50, first.Rooms.PageSize);
        Assert.Equal(5, second.Rooms.Items.Count);
        Assert.Equal("R50", second.Rooms.Items[0].Name);
        Assert.Empty(third.Rooms.Items);
        Assert.Equal(3, third.Rooms.Page);
    }

    [Theory]
    [InlineData(0, "page")]
    [InlineData(-1, "page")]
    public async Task A_page_below_one_is_refused(int page, string field)
    {
        var failure = await Assert.ThrowsAsync<AppException>(() => Search().HandleAsync(Query(page: page), Token));

        Assert.Equal(ErrorCodes.ValidationFailed, failure.Code);
        Assert.Contains(field, failure.Errors!.Keys);
    }

    [Fact]
    public async Task Non_positive_numbers_are_refused_with_their_field()
    {
        var failure = await Assert.ThrowsAsync<AppException>(
            () => Search().HandleAsync(Query(guests: 0, maxRate: 0), Token));

        Assert.Equal(["guests", "maxRate"], failure.Errors!.Keys.Order());
        Assert.Contains("maxRate", (await Assert.ThrowsAsync<AppException>(
            () => Search().HandleAsync(Query(maxRate: -5), Token))).Errors!.Keys);
        Assert.Contains("guests", (await Assert.ThrowsAsync<AppException>(
            () => Search().HandleAsync(Query(guests: -1), Token))).Errors!.Keys);
    }

    [Fact]
    public async Task Dates_and_guests_are_required_and_each_missing_one_is_named()
    {
        var failure = await Assert.ThrowsAsync<AppException>(() => Search().HandleAsync(
            new RoomSearch(null, null, null, null, null, null, null), Token));

        Assert.Equal(ErrorCodes.ValidationFailed, failure.Code);
        Assert.Equal(["checkIn", "checkOut", "guests"], failure.Errors!.Keys.Order());
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    public async Task A_stay_is_one_to_thirty_nights(int nights, bool accepted)
    {
        var (hotel, type) = await BaseAsync();
        await CatalogData.RoomAsync(Database, hotel, type);
        var day = new DateOnly(2026, 6, 15);   // the hotel's today: check-in today is accepted

        var search = Search().HandleAsync(Query(checkIn: day, checkOut: day.AddDays(nights)), Token);

        if (accepted)
            Assert.Equal(nights, Assert.Single((await search).Rooms.Items).Nights);
        else
            Assert.Contains("checkOut", (await Assert.ThrowsAsync<AppException>(() => search)).Errors!.Keys);
    }

    [Fact]
    public async Task The_dates_must_be_given_and_in_order()
    {
        var day = new DateOnly(2026, 7, 1);

        Assert.Contains("checkOut", (await Assert.ThrowsAsync<AppException>(
            () => Search().HandleAsync(Query(checkIn: day), Token))).Errors!.Keys);
        Assert.Contains("checkIn", (await Assert.ThrowsAsync<AppException>(
            () => Search().HandleAsync(Query(checkOut: day), Token))).Errors!.Keys);
        Assert.Contains("checkOut", (await Assert.ThrowsAsync<AppException>(
            () => Search().HandleAsync(Query(checkIn: day, checkOut: day), Token))).Errors!.Keys);
    }

    [Fact]
    public async Task A_past_check_in_is_judged_by_each_hotels_own_date()
    {
        // 20:00 UTC on 15 June: the 16th in Auckland, the 15th in Pago Pago.
        var (auckland, a) = await BaseAsync("Auckland", "Pacific/Auckland");
        var (pago, b) = await BaseAsync("Pago", "Pacific/Pago_Pago");
        await CatalogData.RoomAsync(Database, auckland, a, "In Auckland");
        await CatalogData.RoomAsync(Database, pago, b, "In Pago");
        var day = new DateOnly(2026, 6, 15);
        var out_ = day.AddDays(1);

        // Without a hotel, the hotel where the day has passed is left out.
        var all = await Search().HandleAsync(Query(checkIn: day, checkOut: out_), Token);
        Assert.Equal(["In Pago"], all.Rooms.Items.Select(r => r.Name));

        // With that hotel chosen it is a field error.
        var failure = await Assert.ThrowsAsync<AppException>(
            () => Search().HandleAsync(Query(hotelId: auckland.Id, checkIn: day, checkOut: out_), Token));
        Assert.Contains("checkIn", failure.Errors!.Keys);

        // Past in every hotel.
        var yesterday = day.AddDays(-1);
        Assert.Contains("checkIn", (await Assert.ThrowsAsync<AppException>(
            () => Search().HandleAsync(Query(checkIn: yesterday, checkOut: day), Token))).Errors!.Keys);

        // Today is allowed where it is today.
        Assert.Single((await Search().HandleAsync(Query(hotelId: pago.Id, checkIn: day, checkOut: out_), Token)).Rooms.Items);
    }

    [Fact]
    public async Task An_unknown_or_inactive_hotel_filter_finds_nothing()
    {
        var (hotel, type) = await BaseAsync();
        await CatalogData.RoomAsync(Database, hotel, type);
        var closed = await CatalogData.HotelAsync(Database, "Closed", active: false);

        Assert.Empty((await Search().HandleAsync(Query(hotelId: 999), Token)).Rooms.Items);
        Assert.Empty((await Search().HandleAsync(Query(hotelId: closed.Id), Token)).Rooms.Items);
    }

    [Fact]
    public async Task Search_options_list_only_active_hotels_with_their_own_date_and_every_type_and_amenity()
    {
        await BaseAsync("Auckland", "Pacific/Auckland");
        await BaseAsync("Pago", "Pacific/Pago_Pago");
        await CatalogData.HotelAsync(Database, "Closed", active: false);
        await CatalogData.AmenityAsync(Database, "Pool");

        var options = await new GetSearchOptions(Database.Factory(), new HotelClock(_time)).HandleAsync(Token);

        Assert.Equal(["Auckland", "Pago"], options.Hotels.Select(h => h.Name));
        Assert.Equal([new DateOnly(2026, 6, 16), new DateOnly(2026, 6, 15)], options.Hotels.Select(h => h.HotelToday));
        Assert.Equal(["Auckland type", "Pago type"], options.RoomTypes.Select(t => t.Name));
        Assert.Equal(["Pool"], options.Amenities.Select(t => t.Name));
    }

    [Fact]
    public async Task A_guest_reads_a_room_with_all_its_details_and_photos_in_order()
    {
        var (hotel, type) = await BaseAsync("Auckland", "Pacific/Auckland");
        var pool = await CatalogData.AmenityAsync(Database, "Pool");
        var (one, two) = (_images!.AddFile(), _images.AddFile());
        var room = await CatalogData.RoomAsync(Database, hotel, type, "Sea view", 150, 3,
            files: [two, one], amenityIds: [pool.Id]);

        var details = await Get().HandleAsync(CatalogData.Guest, room.Id, Token);

        Assert.Equal("Sea view", details.Name);
        Assert.Equal("Auckland", details.HotelName);
        Assert.Equal("1 Main Street", details.HotelAddress);
        Assert.Equal(new DateOnly(2026, 6, 16), details.HotelToday);
        Assert.Equal("Auckland type", details.TypeName);
        Assert.Equal(["Pool"], details.Amenities);
        Assert.Equal("Details", details.Details);
        Assert.Equal(300m, details.SizeSqFt);
        Assert.Equal(3, details.Occupancy);
        Assert.Equal(150m, details.NightlyRate);
        Assert.Equal([$"http://img.example.test:5101/images/{two}", $"http://img.example.test:5101/images/{one}"],
            details.ImageUrls);
        Assert.Null(details.AverageRating);
        Assert.Equal(0, details.ReviewCount);
    }

    [Fact]
    public async Task A_room_that_is_deleted_inactive_or_in_an_inactive_hotel_is_not_found()
    {
        var (hotel, type) = await BaseAsync();
        var closed = await CatalogData.HotelAsync(Database, "Closed", active: false);
        var ids = new[]
        {
            (await CatalogData.RoomAsync(Database, hotel, type, "Deleted", deleted: true)).Id,
            (await CatalogData.RoomAsync(Database, hotel, type, "Off", active: false)).Id,
            (await CatalogData.RoomAsync(Database, closed, type, "Closed")).Id,
            12345,
        };

        foreach (var id in ids)
        {
            var failure = await Assert.ThrowsAsync<AppException>(() => Get().HandleAsync(CatalogData.Guest, id, Token));
            Assert.Equal(ErrorCodes.NotFound, failure.Code);
        }
    }

    [Theory]
    [InlineData("User", true)]
    [InlineData("Developer", true)]
    [InlineData("Admin", false)]
    public async Task Only_guest_roles_read_a_room(string role, bool allowed)
    {
        var (hotel, type) = await BaseAsync();
        var room = await CatalogData.RoomAsync(Database, hotel, type);
        var person = CatalogData.Person("p", role);

        if (allowed)
            Assert.Equal(room.Id, (await Get().HandleAsync(person, room.Id, Token)).RoomId);
        else
            Assert.Equal(ErrorCodes.Forbidden,
                (await Assert.ThrowsAsync<AppException>(() => Get().HandleAsync(person, room.Id, Token))).Code);
    }
}
