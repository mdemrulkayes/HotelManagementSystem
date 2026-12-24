using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Common.Contracts.Catalog;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;

namespace HotelManagementSystem.UnitTests.Business;

public sealed class CatalogApiTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    [Fact]
    public async Task Anyone_reads_the_search_options_and_the_dates_are_the_hotels_own()
    {
        await using var database = await SqlDatabase.CreateAsync();
        var hotel = await CatalogData.HotelAsync(database, "Grand");
        await CatalogData.HotelAsync(database, "Closed", active: false);
        await CatalogData.TypeAsync(database, "Suite");
        await CatalogData.AmenityAsync(database, "Pool");
        await using var host = TestSignIn.Host(database.ConnectionString);
        using var client = TestSignIn.Client(host);

        var response = await client.GetAsync("/api/search-options", Token);
        var options = await response.Content.ReadFromJsonAsync<SearchOptions>(Json, Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var found = Assert.Single(options!.Hotels);
        Assert.Equal(hotel.Id, found.Id);
        Assert.Equal(DateOnly.FromDateTime(DateTime.UtcNow), found.HotelToday, new DayCloseEnough());
        Assert.Equal(["Suite"], options.RoomTypes.Select(t => t.Name));
        Assert.Equal(["Pool"], options.Amenities.Select(t => t.Name));
        using var raw = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        Assert.Matches(@"^\d{4}-\d\d-\d\d$", raw.RootElement.GetProperty("hotels")[0].GetProperty("hotelToday").GetString()!);
    }

    private sealed class DayCloseEnough : IEqualityComparer<DateOnly>
    {
        // A test running over midnight UTC still passes.
        public bool Equals(DateOnly x, DateOnly y) => Math.Abs(x.DayNumber - y.DayNumber) <= 1;
        public int GetHashCode(DateOnly obj) => 0;
    }

    [Fact]
    public async Task Anyone_searches_rooms_with_filters_and_a_repeated_amenity_parameter()
    {
        await using var database = await SqlDatabase.CreateAsync();
        var hotel = await CatalogData.HotelAsync(database, "Grand", tax: 10);
        var type = await CatalogData.TypeAsync(database);
        var pool = await CatalogData.AmenityAsync(database, "Pool");
        var wifi = await CatalogData.AmenityAsync(database, "Wi-Fi");
        await CatalogData.RoomAsync(database, hotel, type, "Both", 100, 2, amenityIds: [pool.Id, wifi.Id]);
        await CatalogData.RoomAsync(database, hotel, type, "One", 100, 2, amenityIds: [pool.Id]);
        await using var host = TestSignIn.Host(database.ConnectionString);
        using var client = TestSignIn.Client(host);
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30);

        var url = $"/api/rooms?checkIn={day:yyyy-MM-dd}&checkOut={day.AddDays(2):yyyy-MM-dd}&guests=2&hotelId={hotel.Id}"
            + $"&typeId={type.Id}&amenityIds={pool.Id}&amenityIds={wifi.Id}&maxRate=150.5&page=1";
        var result = await client.GetFromJsonAsync<RoomSearchResult>(url, Json, Token);

        var room = Assert.Single(result!.Rooms.Items);
        Assert.Equal("Both", room.Name);
        Assert.Equal(2, room.Nights);
        Assert.Equal(220m, room.Total);
        Assert.True(result.AnyRoomsExist);
        Assert.Equal(1, result.Rooms.TotalCount);
        Assert.Equal(50, result.Rooms.PageSize);
    }

    [Fact]
    public async Task A_search_with_no_query_works_for_a_visitor()
    {
        await using var host = TestSignIn.Host((await SqlDatabase.CreateAsync()).ConnectionString);
        using var client = TestSignIn.Client(host);

        var result = await client.GetFromJsonAsync<RoomSearchResult>("/api/rooms?checkIn=2099-01-01&checkOut=2099-01-02&guests=1", Json, Token);

        Assert.Empty(result!.Rooms.Items);
        Assert.False(result.AnyRoomsExist);
        Assert.Equal(1, result.Rooms.Page);
    }

    [Theory]
    [InlineData("page=0", "page")]
    [InlineData("guests=0", "guests")]
    [InlineData("maxRate=-1", "maxRate")]
    [InlineData("maxRate=0", "maxRate")]
    [InlineData("checkIn=2099-01-02&checkOut=2099-01-01", "checkOut")]
    [InlineData("checkIn=2099-01-02", "checkOut")]
    public async Task A_bad_search_is_400_naming_the_field(string query, string field)
    {
        await using var database = await SqlDatabase.CreateAsync();
        await using var host = TestSignIn.Host(database.ConnectionString);
        using var client = TestSignIn.Client(host);

        var response = await client.GetAsync($"/api/rooms?{query}", Token);
        var body = await response.Content.ReadAsStringAsync(Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(ErrorCodes.ValidationFailed, json.RootElement.GetProperty("code").GetString());
        Assert.True(json.RootElement.GetProperty("errors").TryGetProperty(field, out _), body);
        Assert.True(json.RootElement.TryGetProperty("referenceId", out _));
    }

    [Theory]
    [InlineData("checkIn=tomorrow")]
    [InlineData("guests=two")]
    [InlineData("hotelId=x")]
    public async Task An_unreadable_search_value_is_400_without_internal_names(string query)
    {
        await using var host = TestSignIn.Host();
        using var client = TestSignIn.Client(host);

        var response = await client.GetAsync($"/api/rooms?{query}", Token);
        var body = await response.Content.ReadAsStringAsync(Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("Exception", body);
    }

    [Fact]
    public async Task One_room_needs_a_signed_in_guest()
    {
        await using var database = await SqlDatabase.CreateAsync();
        var room = await CatalogData.RoomAsync(database, await CatalogData.HotelAsync(database),
            await CatalogData.TypeAsync(database));
        await using var host = TestSignIn.Host(database.ConnectionString);

        using (var visitor = TestSignIn.Client(host))
            Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync($"/api/rooms/{room.Id}", Token)).StatusCode);
        using (var admin = TestSignIn.Client(host, "admin-9", "Admin"))
            Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync($"/api/rooms/{room.Id}", Token)).StatusCode);
        foreach (var role in new[] { "User", "Developer" })
        {
            using var guest = TestSignIn.Client(host, "guest-" + role, role);
            var details = await guest.GetFromJsonAsync<RoomDetails>($"/api/rooms/{room.Id}", Json, Token);
            Assert.Equal(room.Id, details!.RoomId);
        }
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("inactive")]
    [InlineData("hotel")]
    [InlineData("missing")]
    public async Task A_room_that_cannot_be_offered_is_404_with_a_code(string why)
    {
        await using var database = await SqlDatabase.CreateAsync();
        var type = await CatalogData.TypeAsync(database);
        var hotel = await CatalogData.HotelAsync(database, active: why != "hotel");
        var id = why == "missing"
            ? 12345
            : (await CatalogData.RoomAsync(database, hotel, type, active: why != "inactive", deleted: why == "deleted")).Id;
        await using var host = TestSignIn.Host(database.ConnectionString);
        using var client = TestSignIn.Client(host, "guest-1", "User");

        var response = await client.GetAsync($"/api/rooms/{id}", Token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        Assert.Equal(ErrorCodes.NotFound, json.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_old_room_endpoint_still_answers_until_the_old_screens_are_replaced()
    {
        await using var database = await SqlDatabase.CreateAsync();
        await using var host = TestSignIn.Host(database.ConnectionString);
        using var client = TestSignIn.Client(host);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/hotelrooms", Token)).StatusCode);
    }

    private static string NewRoot() => Path.Combine(Path.GetTempPath(), "hms-api-img-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task An_image_file_is_served_to_anyone_with_safe_headers()
    {
        var root = NewRoot();
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root, "a1.png"), CatalogData.Images.Png, Token);
            await File.WriteAllBytesAsync(Path.Combine(root, "b2.JPG"), CatalogData.Images.Jpeg, Token);
            await File.WriteAllBytesAsync(Path.Combine(root, "c3.jpeg"), CatalogData.Images.Jpeg, Token);
            await using var host = TestSignIn.Host(overrides: ("Images:Root", root));
            using var client = TestSignIn.Client(host);

            foreach (var (name, type) in new[] { ("a1.png", "image/png"), ("b2.JPG", "image/jpeg"), ("c3.jpeg", "image/jpeg") })
            {
                var response = await client.GetAsync($"/images/{name}", Token);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal(type, response.Content.Headers.ContentType!.MediaType);
                Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
                var cache = Assert.Single(response.Headers.GetValues("Cache-Control"));
                Assert.Contains("immutable", cache);
                Assert.Contains("max-age=31536000", cache);
                Assert.Contains("default-src 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
                Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync(Token));
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("/images/missing.png")]
    [InlineData("/images/notes.txt")]
    [InlineData("/images/secret.png.bak")]
    [InlineData("/images/..%2fsecret.png")]
    [InlineData("/images/%2e%2e/secret.png")]
    [InlineData("/images/..%5csecret.png")]
    [InlineData("/images/sub/inner.png")]
    [InlineData("/images/")]
    [InlineData("/images")]
    public async Task Anything_else_under_images_is_404_and_nothing_outside_the_folder_is_reachable(string path)
    {
        var parent = NewRoot();
        var root = Path.Combine(parent, "images");
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(parent, "secret.png"), CatalogData.Images.Png, Token);
            await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "text", Token);
            await File.WriteAllTextAsync(Path.Combine(root, "secret.png.bak"), "text", Token);
            await File.WriteAllBytesAsync(Path.Combine(root, "sub", "inner.png"), CatalogData.Images.Png, Token);
            await using var host = TestSignIn.Host(overrides: ("Images:Root", root));
            using var client = TestSignIn.Client(host);

            var response = await client.GetAsync(path, Token);

            Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest, path + " " + response.StatusCode);
        }
        finally
        {
            Directory.Delete(parent, true);
        }
    }

    [Fact]
    public async Task Images_are_public_even_though_every_other_route_needs_a_token()
    {
        var root = NewRoot();
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root, "a.png"), CatalogData.Images.Png, Token);
            await using var host = TestSignIn.Host(overrides: ("Images:Root", root));
            using var client = TestSignIn.Client(host);

            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/images/a.png", Token)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me", Token)).StatusCode);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
