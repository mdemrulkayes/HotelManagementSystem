using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HotelManagementSystem.IntegrationTests.Infrastructure;

namespace HotelManagementSystem.IntegrationTests;

/// <summary>
/// AC-M7-01, AC-M6-04, AC-M2-04: the existing endpoints answer in camelCase on an upgraded database, for an old
/// account that has signed in with a provider. Tests add rows but none changes what another reads.
/// </summary>
public sealed class UpgradedApiTests(UpgradedApi upgraded) : IClassFixture<UpgradedApi>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The old guest, with a verified email, as a provider sees them. Always the same subject.</summary>
    private HttpClient Guest() => upgraded.Api.ClientFor(LocalProvider.Primary.Token("subject-of-gina",
        UpgradedApi.Guest, name: "Gina Guest"));

    [Fact]
    public async Task M6_04_the_old_rooms_appear_in_the_search_under_one_default_hotel()
    {
        using var client = upgraded.Api.CreateHttpsClient();

        var result = await (await client.GetAsync("/api/rooms" + CatalogueApiTests.WithStay(""), Token)).JsonAsync();

        Responses.AssertCamelCase(result);
        Assert.True(result.GetProperty("anyRoomsExist").GetBoolean());
        var rooms = result.GetProperty("rooms");
        var byId = rooms.GetProperty("items").EnumerateArray().ToDictionary(r => r.GetProperty("roomId").GetInt32());
        // The deleted room 3 and the inactive room 6 do not appear; the others keep their names and rates.
        Assert.Equal([1, 2, 4, 5, 7], byId.Keys.Order());
        Assert.Equal(5, rooms.GetProperty("totalCount").GetInt32());
        Assert.Equal(["Injected Room", "Plain Room", "Blue Room", "Green Room", "Taken Room"],
            rooms.GetProperty("items").EnumerateArray().Select(r => r.GetProperty("name").GetString()));
        Assert.Equal(110.00m, byId[1].GetProperty("nightlyRate").GetDecimal());
        Assert.Equal(120.50m, byId[2].GetProperty("nightlyRate").GetDecimal());
        Assert.Equal(2, byId[1].GetProperty("occupancy").GetInt32());
        Assert.All(byId.Values, r =>
        {
            Assert.Equal("Default hotel", r.GetProperty("hotelName").GetString());
            Assert.Equal("Standard", r.GetProperty("typeName").GetString());
            Assert.Equal(0, r.GetProperty("amenities").GetArrayLength());
            // No tax was ever charged in the old application.
            Assert.Equal(0m, r.GetProperty("taxPercent").GetDecimal());
            Assert.Equal(r.GetProperty("nightlyRate").GetDecimal(), r.GetProperty("total").GetDecimal());
        });
        // Only the rooms with a photo of the old application have an address, and it is one of this API's.
        Assert.Equal(JsonValueKind.Null, byId[5].GetProperty("imageUrl").ValueKind);
        var image = byId[1].GetProperty("imageUrl");
        if (image.ValueKind == JsonValueKind.String)
            Assert.StartsWith("http://api.example.test/images/", image.GetString());
    }

    [Fact]
    public async Task M6_04_the_default_hotel_and_the_standard_type_are_offered_as_search_options()
    {
        using var client = upgraded.Api.CreateHttpsClient();

        var options = await (await client.GetAsync("/api/search-options", Token)).JsonAsync();

        Responses.AssertCamelCase(options);
        Assert.Equal(["Default hotel"], options.GetProperty("hotels").EnumerateArray().Select(h => h.GetProperty("name").GetString()));
        Assert.Equal(["Standard"], options.GetProperty("roomTypes").EnumerateArray().Select(t => t.GetProperty("name").GetString()));
        Assert.Equal(0, options.GetProperty("amenities").GetArrayLength());
    }

    [Fact]
    public async Task M6_04_an_old_room_opens_for_a_guest_in_the_new_shape_and_a_closed_one_does_not()
    {
        using var client = Guest();

        var room = await (await client.GetAsync("/api/rooms/2", Token)).JsonAsync();
        var closed = await client.GetAsync("/api/rooms/6", Token);
        var deleted = await client.GetAsync("/api/rooms/3", Token);

        Responses.AssertCamelCase(room);
        Assert.Equal(2, room.GetProperty("roomId").GetInt32());
        Assert.Equal("Green Room", room.GetProperty("name").GetString());
        Assert.Equal("Default hotel", room.GetProperty("hotelName").GetString());
        Assert.Equal("Fake garden room", room.GetProperty("details").GetString());
        Assert.Equal(300m, room.GetProperty("sizeSqFt").GetDecimal());
        Assert.Equal(3, room.GetProperty("occupancy").GetInt32());
        Assert.Equal(120.50m, room.GetProperty("nightlyRate").GetDecimal());
        await closed.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        await deleted.ProblemAsync(HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task M2_04_the_previous_paid_order_of_an_old_account_is_still_theirs()
    {
        using var client = Guest();

        var booking = await (await client.GetAsync("/api/bookings/1", Token)).JsonAsync();
        var list = await (await client.GetAsync("/api/bookings", Token)).JsonAsync();

        Responses.AssertCamelCase(booking);
        Assert.Equal(1, booking.GetProperty("roomId").GetInt32());
        // Order 3 belongs to somebody else.
        var ids = list.GetProperty("items").EnumerateArray().Select(b => b.GetProperty("bookingId").GetInt32()).ToList();
        Assert.Contains(1, ids);
        Assert.DoesNotContain(3, ids);
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("POST", "/cancel")]
    [InlineData("POST", "/check-payment")]
    [InlineData("POST", "/abandon")]
    public async Task M2_04_another_guests_booking_is_not_found_and_nothing_changes(string method, string action)
    {
        const string Row = "SELECT CONCAT(Status, '|', RefundState, '|', PaymentReceivedUtc, '|', UserId) FROM Bookings WHERE Id = 3";
        using var client = Guest();
        var before = await Database.ScalarAsync<string>(upgraded.ConnectionString, Row);
        using var request = new HttpRequestMessage(new HttpMethod(method), $"/api/bookings/3{action}");

        var response = await client.SendAsync(request, Token);

        await response.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        Assert.Equal(before, await Database.ScalarAsync<string>(upgraded.ConnectionString, Row));
    }

    [Fact]
    public async Task M4_10_checkout_without_a_Stripe_key_is_a_clear_problem_and_holds_no_room()
    {
        using var client = Guest();

        var response = await client.PostAsJsonAsync("/api/bookings",
            new { roomId = 5, checkIn = "2027-05-01", checkOut = "2027-05-03", guests = 1 }, Token);

        var problem = await response.ProblemAsync(HttpStatusCode.ServiceUnavailable, "payment_unavailable");
        Responses.AssertNoInternals(problem.GetRawText());
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM Bookings WHERE RoomId = 5 AND Status = 1"));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(999999)]
    public async Task M2_10_checkout_of_a_deleted_closed_or_missing_room_is_not_found_and_stores_nothing(int roomId)
    {
        using var client = Guest();

        var response = await client.PostAsJsonAsync("/api/bookings",
            new { roomId, checkIn = "2027-05-01", checkOut = "2027-05-03", guests = 1 }, Token);

        var problem = await response.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        Responses.AssertNoInternals(problem.GetRawText());
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM Bookings WHERE RoomId = @r AND CheckIn = '2027-05-01'", ("@r", roomId)));
    }

    private Task<int> CountAsync(string sql, params (string, object)[] parameters) =>
        Database.ScalarAsync<int>(upgraded.ConnectionString, sql, parameters);
}
