using System.Net;
using System.Text.Json;
using HotelManagementSystem.IntegrationTests.Infrastructure;

namespace HotelManagementSystem.IntegrationTests;

/// <summary>
/// AC-HT-02, AC-HT-04, AC-AM-02, AC-AM-03, AC-S4-01, AC-S4-02, AC-M5-14: E4 (search options), E5 (room search) and
/// E6 (room details) over HTTP, on a database with a small catalogue (see <see cref="CatalogueApi"/>).
/// </summary>
public sealed class CatalogueApiTests(CatalogueApi catalogue) : IClassFixture<CatalogueApi>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HttpClient Anonymous() => catalogue.Api.CreateHttpsClient();

    private HttpClient As(string role) => catalogue.Api.ClientFor(
        LocalProvider.Primary.Token("sub-" + role, role + "@example.test", roles: [role]));

    private async Task<JsonElement> SearchAsync(string query = "")
    {
        using var client = Anonymous();
        var result = await (await client.GetAsync("/api/rooms" + WithStay(query), Token)).JsonAsync();
        Responses.AssertCamelCase(result);
        return result;
    }

    /// <summary>A search always names dates and guests (M3-01): one night, one guest where the test does not say.</summary>
    internal static string WithStay(string query)
    {
        var checkIn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30);
        if (!query.Contains("checkIn=")) query += $"&checkIn={checkIn:yyyy-MM-dd}&checkOut={checkIn.AddDays(1):yyyy-MM-dd}";
        if (!query.Contains("guests=")) query += "&guests=1";
        return "?" + query.TrimStart('?', '&');
    }

    [Fact]
    public async Task M3_01_a_search_without_dates_and_guests_is_refused_naming_every_field()
    {
        using var client = Anonymous();

        var problem = await (await client.GetAsync("/api/rooms", Token)).ProblemAsync(HttpStatusCode.BadRequest, "validation_failed");

        Assert.Equal(["checkIn", "checkOut", "guests"],
            problem.GetProperty("errors").EnumerateObject().Select(e => e.Name).Order(StringComparer.Ordinal));
    }

    private static string[] Names(JsonElement result) => result.GetProperty("rooms").GetProperty("items")
        .EnumerateArray().Select(r => r.GetProperty("name").GetString()!).ToArray();

    private string Harbour => $"?hotelId={catalogue.HarbourHotel}";

    // ---------------------------------------------------------------- E4

    [Fact]
    public async Task HT_02_search_options_list_active_hotels_types_and_amenities_for_anyone()
    {
        using var client = Anonymous();

        var response = await client.GetAsync("/api/search-options", Token);

        var options = await response.JsonAsync();
        Responses.AssertCamelCase(options);
        Assert.Equal(["amenities", "hotels", "roomTypes"],
            options.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        var hotels = options.GetProperty("hotels").EnumerateArray().ToList();
        // The inactive hotel is not offered; the others carry their own date as yyyy-MM-dd.
        Assert.Equal(["Qa Crowd", "Qa Harbour"], hotels.Select(h => h.GetProperty("name").GetString()).Order());
        Assert.All(hotels, h =>
        {
            Assert.Equal(["hotelToday", "id", "name"],
                h.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
            Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", h.GetProperty("hotelToday").GetString()!);
        });
        var types = options.GetProperty("roomTypes").EnumerateArray()
            .ToDictionary(t => t.GetProperty("name").GetString()!, t => t.GetProperty("id").GetInt32());
        Assert.Equal(catalogue.SuiteType, types["Qa Suite"]);
        Assert.Equal(catalogue.SingleType, types["Qa Single"]);
        var amenities = options.GetProperty("amenities").EnumerateArray()
            .Select(a => a.GetProperty("name").GetString()!).ToList();
        Assert.Contains("Qa Wifi", amenities);
        Assert.Equal(amenities.Order(StringComparer.OrdinalIgnoreCase), amenities);
        Assert.NotEmpty(Assert.Single(response.Headers.GetValues("X-Reference-Id")));
    }

    [Fact]
    public async Task M2_03_search_options_ignore_a_bad_token_because_they_are_public()
    {
        using var client = catalogue.Api.ClientFor("not-a-token");

        var response = await client.GetAsync("/api/search-options", Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---------------------------------------------------------------- E5 contract

    [Fact]
    public async Task HT_02_a_room_summary_has_the_documented_fields_and_a_priced_night()
    {
        var result = await SearchAsync(Harbour);

        var rooms = result.GetProperty("rooms");
        Assert.Equal(["items", "page", "pageSize", "totalCount"],
            rooms.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(1, rooms.GetProperty("page").GetInt32());
        Assert.Equal(50, rooms.GetProperty("pageSize").GetInt32());
        Assert.True(result.GetProperty("anyRoomsExist").GetBoolean());
        var alpha = rooms.GetProperty("items").EnumerateArray()
            .Single(r => r.GetProperty("roomId").GetInt32() == catalogue.Alpha);
        Assert.Equal(["amenities", "averageRating", "currency", "hotelId", "hotelName", "imageUrl", "name", "nightlyRate",
                "nights", "occupancy", "reviewCount", "roomId", "subtotal", "tax", "taxPercent", "total", "typeName"],
            alpha.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("Qa Harbour", alpha.GetProperty("hotelName").GetString());
        Assert.Equal("Qa Suite", alpha.GetProperty("typeName").GetString());
        Assert.Equal(["Qa Pool", "Qa Wifi"], alpha.GetProperty("amenities").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal(4, alpha.GetProperty("occupancy").GetInt32());
        // One night at 200 plus 10 % tax. Money is a JSON number.
        Assert.Equal(JsonValueKind.Number, alpha.GetProperty("nightlyRate").ValueKind);
        Assert.Equal(1, alpha.GetProperty("nights").GetInt32());
        Assert.Equal(200m, alpha.GetProperty("nightlyRate").GetDecimal());
        Assert.Equal(200m, alpha.GetProperty("subtotal").GetDecimal());
        Assert.Equal(10m, alpha.GetProperty("taxPercent").GetDecimal());
        Assert.Equal(20m, alpha.GetProperty("tax").GetDecimal());
        Assert.Equal(220m, alpha.GetProperty("total").GetDecimal());
        Assert.Equal("USD", alpha.GetProperty("currency").GetString());
        Assert.Equal(JsonValueKind.Null, alpha.GetProperty("averageRating").ValueKind);
        Assert.Equal(0, alpha.GetProperty("reviewCount").GetInt32());
        // The first photo by its sort order, as an absolute address built from the public base address.
        Assert.Equal("http://api.example.test/images/b-second.jpg", alpha.GetProperty("imageUrl").GetString());
    }

    [Fact]
    public async Task HT_02_a_room_without_photos_has_no_image_address()
    {
        var result = await SearchAsync(Harbour);

        var beta = result.GetProperty("rooms").GetProperty("items").EnumerateArray()
            .Single(r => r.GetProperty("roomId").GetInt32() == catalogue.Beta);
        Assert.Equal(JsonValueKind.Null, beta.GetProperty("imageUrl").ValueKind);
    }

    [Fact]
    public async Task S4_01_dates_set_the_nights_and_the_price()
    {
        var checkIn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30);

        var result = await SearchAsync($"{Harbour}&checkIn={checkIn:yyyy-MM-dd}&checkOut={checkIn.AddDays(3):yyyy-MM-dd}");

        var beta = result.GetProperty("rooms").GetProperty("items").EnumerateArray()
            .Single(r => r.GetProperty("roomId").GetInt32() == catalogue.Beta);
        Assert.Equal(3, beta.GetProperty("nights").GetInt32());
        Assert.Equal(80m, beta.GetProperty("nightlyRate").GetDecimal());
        Assert.Equal(240m, beta.GetProperty("subtotal").GetDecimal());
        Assert.Equal(24m, beta.GetProperty("tax").GetDecimal());
        Assert.Equal(264m, beta.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task HT_02_only_active_rooms_of_active_hotels_are_offered_in_order_of_rate_then_name()
    {
        var harbour = await SearchAsync(Harbour);
        var dormant = await SearchAsync($"?hotelId={catalogue.DormantHotel}");

        // Switched off, deleted and (below) a room of an inactive hotel never show.
        Assert.Equal(["Qa Beta", "Qa Gamma", "Qa Alpha"], Names(harbour));
        Assert.Empty(Names(dormant));
        Assert.Equal(0, dormant.GetProperty("rooms").GetProperty("totalCount").GetInt32());
        // Rooms exist elsewhere, so this is "no match", not "no rooms at all".
        Assert.True(dormant.GetProperty("anyRoomsExist").GetBoolean());
        var everywhere = await SearchAsync();
        Assert.DoesNotContain("Qa Hidden by hotel", AllNames(everywhere));
        Assert.DoesNotContain("Qa Switched off", AllNames(everywhere));
        Assert.DoesNotContain("Qa Removed", AllNames(everywhere));

        static string[] AllNames(JsonElement r) => Names(r);
    }

    [Fact]
    public async Task HT_02_a_search_without_a_hotel_pages_by_fifty_and_a_page_past_the_end_is_empty()
    {
        var first = await SearchAsync();
        var second = await SearchAsync("?page=2");
        var past = await SearchAsync("?page=99");

        // 3 Harbour rooms and the crowd of rooms.
        var total = 3 + CatalogueApi.ManyRooms;
        Assert.Equal(total, first.GetProperty("rooms").GetProperty("totalCount").GetInt32());
        Assert.Equal(50, Names(first).Length);
        Assert.Equal(total - 50, Names(second).Length);
        Assert.Equal(2, second.GetProperty("rooms").GetProperty("page").GetInt32());
        Assert.Empty(Names(past));
        Assert.Equal(total, past.GetProperty("rooms").GetProperty("totalCount").GetInt32());
        // Cheapest first across pages: no room of page 2 is cheaper than the last of page 1.
        Assert.Equal(first.GetProperty("rooms").GetProperty("items").EnumerateArray().Select(r => r.GetProperty("nightlyRate").GetDecimal()).Order(),
            first.GetProperty("rooms").GetProperty("items").EnumerateArray().Select(r => r.GetProperty("nightlyRate").GetDecimal()));
        Assert.True(first.GetProperty("rooms").GetProperty("items").EnumerateArray().Last().GetProperty("nightlyRate").GetDecimal()
            <= second.GetProperty("rooms").GetProperty("items").EnumerateArray().First().GetProperty("nightlyRate").GetDecimal());
    }

    // ---------------------------------------------------------------- E5 filters and binding

    [Fact]
    public async Task AM_03_repeated_amenity_ids_all_have_to_be_present()
    {
        var wifi = await SearchAsync($"{Harbour}&amenityIds={catalogue.Wifi}");
        var wifiAndPool = await SearchAsync($"{Harbour}&amenityIds={catalogue.Wifi}&amenityIds={catalogue.Pool}");
        var all = await SearchAsync($"{Harbour}&amenityIds={catalogue.Gym}&amenityIds={catalogue.Pool}&amenityIds={catalogue.Wifi}");

        Assert.Equal(["Qa Beta", "Qa Gamma", "Qa Alpha"], Names(wifi));
        Assert.Equal(["Qa Gamma", "Qa Alpha"], Names(wifiAndPool));
        Assert.Equal(["Qa Gamma"], Names(all));
    }

    [Fact]
    public async Task AM_03_a_repeated_or_unknown_amenity_id_is_handled_without_error()
    {
        var twice = await SearchAsync($"{Harbour}&amenityIds={catalogue.Pool}&amenityIds={catalogue.Pool}");
        var unknown = await SearchAsync($"{Harbour}&amenityIds={catalogue.Pool}&amenityIds=999999");

        Assert.Equal(["Qa Gamma", "Qa Alpha"], Names(twice));
        Assert.Empty(Names(unknown));
    }

    [Fact]
    public async Task AM_03_type_hotel_guests_and_rate_filters_combine()
    {
        var suites = await SearchAsync($"{Harbour}&typeId={catalogue.SuiteType}");
        var singles = await SearchAsync($"{Harbour}&typeId={catalogue.SingleType}");
        var twoGuests = await SearchAsync($"{Harbour}&guests=2");
        var cheap = await SearchAsync($"{Harbour}&maxRate=120");
        var combined = await SearchAsync(
            $"{Harbour}&typeId={catalogue.SingleType}&guests=2&maxRate=120.00&amenityIds={catalogue.Pool}");
        var none = await SearchAsync($"{Harbour}&typeId={catalogue.SuiteType}&maxRate=100");

        Assert.Equal(["Qa Alpha"], Names(suites));
        Assert.Equal(["Qa Beta", "Qa Gamma"], Names(singles));
        // S4-01: occupancy at least N, rate at most P (the limit itself is allowed).
        Assert.Equal(["Qa Gamma", "Qa Alpha"], Names(twoGuests));
        Assert.Equal(["Qa Beta", "Qa Gamma"], Names(cheap));
        Assert.Equal(["Qa Gamma"], Names(combined));
        Assert.Empty(Names(none));
    }

    [Fact]
    public async Task S4_02_a_search_with_no_match_is_an_empty_page_not_an_error()
    {
        var result = await SearchAsync($"{Harbour}&guests=50");

        Assert.Empty(Names(result));
        Assert.Equal(0, result.GetProperty("rooms").GetProperty("totalCount").GetInt32());
        Assert.True(result.GetProperty("anyRoomsExist").GetBoolean());
    }

    public static IEnumerable<TheoryDataRow<string, string>> BadQueries() =>
    [
        new("page=0", "page"),
        new("page=-3", "page"),
        new("guests=0", "guests"),
        new("guests=-1", "guests"),
        new("maxRate=0", "maxRate"),
        new("maxRate=-5", "maxRate"),
        new("checkIn=2031-05-01", "checkOut"),
        new("checkOut=2031-05-01", "checkIn"),
        new("checkIn=2031-05-03&checkOut=2031-05-03", "checkOut"),
        new("checkIn=2031-05-03&checkOut=2031-05-01", "checkOut"),
        new("checkIn=2001-05-03&checkOut=2001-05-05&guests=1", "checkIn"),
        new(string.Join('&', Enumerable.Range(1, 51).Select(i => $"amenityIds={i}")), "amenityIds"),
    ];

    [Theory]
    [MemberData(nameof(BadQueries))]
    public async Task S4_02_a_value_that_cannot_be_searched_is_a_validation_problem_naming_the_field(string query, string field)
    {
        using var client = Anonymous();

        var response = await client.GetAsync("/api/rooms?" + query, Token);

        var problem = await response.ProblemAsync(HttpStatusCode.BadRequest, "validation_failed");
        Assert.Contains(field, problem.GetProperty("errors").EnumerateObject().Select(p => p.Name));
        Assert.All(problem.GetProperty("errors").EnumerateObject(), p => Assert.True(char.IsLower(p.Name[0])));
        Responses.AssertNoInternals(problem.GetRawText());
    }

    [Theory]
    [InlineData("guests=abc")]
    [InlineData("guests=1.5")]
    [InlineData("maxRate=cheap")]
    [InlineData("hotelId=x")]
    [InlineData("typeId=x")]
    [InlineData("amenityIds=x")]
    [InlineData("amenityIds=1,2")]
    [InlineData("checkIn=tomorrow&checkOut=2031-05-01")]
    [InlineData("page=x")]
    [InlineData("guests=99999999999")]
    public async Task S4_02_a_value_of_the_wrong_type_is_a_validation_problem_not_a_server_error(string query)
    {
        using var client = Anonymous();

        var response = await client.GetAsync("/api/rooms?" + query, Token);

        var problem = await response.ProblemAsync(HttpStatusCode.BadRequest, "validation_failed");
        Responses.AssertNoInternals(problem.GetRawText());
    }

    [Fact]
    public async Task M2_05_unknown_query_parameters_are_ignored()
    {
        var result = await SearchAsync($"{Harbour}&nothing=1&PAGESIZE=500");

        Assert.Equal(3, Names(result).Length);
        Assert.Equal(50, result.GetProperty("rooms").GetProperty("pageSize").GetInt32());
    }

    [Fact]
    public async Task HT_02_an_unknown_hotel_filter_finds_nothing()
    {
        var result = await SearchAsync("?hotelId=999999");

        Assert.Empty(Names(result));
        Assert.True(result.GetProperty("anyRoomsExist").GetBoolean());
    }

    // ---------------------------------------------------------------- E6

    [Theory]
    [InlineData("User")]
    [InlineData("Developer")]
    public async Task AM_02_a_guest_reads_the_details_of_a_room(string role)
    {
        using var client = As(role);

        var response = await client.GetAsync($"/api/rooms/{catalogue.Alpha}", Token);

        var room = await response.JsonAsync();
        Responses.AssertCamelCase(room);
        Assert.Equal(["amenities", "averageRating", "details", "hotelAddress", "hotelId", "hotelName", "hotelToday",
                "imageUrls", "name", "nightlyRate", "occupancy", "reviewCount", "roomId", "sizeSqFt", "typeName"],
            room.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(catalogue.Alpha, room.GetProperty("roomId").GetInt32());
        Assert.Equal("Qa Alpha", room.GetProperty("name").GetString());
        Assert.Equal("Qa Harbour", room.GetProperty("hotelName").GetString());
        Assert.Equal("1 Quay Road", room.GetProperty("hotelAddress").GetString());
        Assert.Equal("Qa Suite", room.GetProperty("typeName").GetString());
        Assert.Equal("Details of Qa Alpha", room.GetProperty("details").GetString());
        Assert.Equal(250.5m, room.GetProperty("sizeSqFt").GetDecimal());
        Assert.Equal(4, room.GetProperty("occupancy").GetInt32());
        Assert.Equal(200m, room.GetProperty("nightlyRate").GetDecimal());
        Assert.Equal(["Qa Pool", "Qa Wifi"], room.GetProperty("amenities").EnumerateArray().Select(a => a.GetString()));
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", room.GetProperty("hotelToday").GetString()!);
        // Photos in the order an admin gave them, as absolute addresses.
        Assert.Equal(["http://api.example.test/images/b-second.jpg", "http://api.example.test/images/a-first.png"],
            room.GetProperty("imageUrls").EnumerateArray().Select(u => u.GetString()));
        Assert.Equal(JsonValueKind.Null, room.GetProperty("averageRating").ValueKind);
        Assert.Equal(0, room.GetProperty("reviewCount").GetInt32());
    }

    [Fact]
    public async Task AM_02_a_room_without_photos_has_an_empty_list_of_addresses()
    {
        using var client = As("User");

        var room = await (await client.GetAsync($"/api/rooms/{catalogue.Beta}", Token)).JsonAsync();

        Assert.Equal(JsonValueKind.Array, room.GetProperty("imageUrls").ValueKind);
        Assert.Equal(0, room.GetProperty("imageUrls").GetArrayLength());
    }

    [Theory]
    [InlineData("anonymous", HttpStatusCode.Unauthorized, "unauthenticated")]
    [InlineData("Admin", HttpStatusCode.Forbidden, "forbidden")]
    public async Task M2_03_room_details_are_for_guests_only(string actor, HttpStatusCode status, string code)
    {
        using var client = actor == "anonymous" ? Anonymous() : As(actor);

        var response = await client.GetAsync($"/api/rooms/{catalogue.Alpha}", Token);

        var problem = await response.ProblemAsync(status, code);
        Assert.DoesNotContain("Qa Alpha", problem.GetRawText());
    }

    [Theory]
    [InlineData("Switched")]
    [InlineData("Removed")]
    [InlineData("InDormantHotel")]
    [InlineData("Missing")]
    public async Task HT_02_a_room_that_cannot_be_offered_is_not_found(string which)
    {
        var id = which switch
        {
            "Switched" => catalogue.Switched,
            "Removed" => catalogue.Removed,
            "InDormantHotel" => catalogue.InDormantHotel,
            _ => 999999,
        };
        using var client = As("User");

        var response = await client.GetAsync($"/api/rooms/{id}", Token);

        var problem = await response.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        Responses.AssertNoInternals(problem.GetRawText());
        Assert.DoesNotContain("Qa ", problem.GetRawText());
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("99999999999")]
    public async Task M2_10_a_room_id_that_is_not_an_id_is_a_not_found_problem(string id)
    {
        using var client = As("User");

        var response = await client.GetAsync($"/api/rooms/{id}", Token);

        var problem = await response.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        Responses.AssertNoInternals(problem.GetRawText());
    }
}
