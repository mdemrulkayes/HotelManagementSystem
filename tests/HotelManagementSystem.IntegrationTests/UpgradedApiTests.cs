using System.Net;
using System.Net.Http.Json;
using HotelManagementSystem.IntegrationTests.Infrastructure;

namespace HotelManagementSystem.IntegrationTests;

/// <summary>
/// AC-M7-01, AC-M6-04, AC-M2-04: the existing endpoints answer in camelCase on an upgraded database, for an old
/// account that has signed in with a provider. Tests add rows but none changes what another reads.
/// </summary>
public sealed class UpgradedApiTests(UpgradedApi upgraded) : IClassFixture<UpgradedApi>
{
    private const string GuestId = "615ee723-8857-4d9b-a1e8-9d77511f888b";
    private const string OtherGuestOrderOwner = "7f0d22e7-eb76-4131-9937-3a4c31790968";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The old guest, with a verified email, as a provider sees them. Always the same subject.</summary>
    private HttpClient Guest() => upgraded.Api.ClientFor(LocalProvider.Primary.Token("subject-of-gina",
        UpgradedApi.Guest, name: "Gina Guest"));

    [Fact]
    public async Task M7_01_the_room_list_shows_the_active_rooms_with_their_images()
    {
        using var client = upgraded.Api.CreateHttpsClient();

        var rooms = await (await client.GetAsync("/api/hotelrooms", Token)).JsonAsync();

        Responses.AssertCamelCase(rooms);
        var byId = rooms.EnumerateArray().ToDictionary(r => r.GetProperty("id").GetInt32());
        // Room 3 is deleted and room 6 inactive. Other tests of this class do not add rooms.
        Assert.Equal([1, 2, 4, 5, 7], byId.Keys.Order());
        Assert.Equal("Blue Room", byId[1].GetProperty("name").GetString());
        Assert.Equal(110.00m, byId[1].GetProperty("regularRate").GetDecimal());
        var image = byId[1].GetProperty("hotelRoomImages")[0];
        Assert.StartsWith("https://localhost:44314/RoomImages/", image.GetProperty("roomImageUrl").GetString());
    }

    [Fact]
    public async Task M7_01_a_signed_in_guest_reads_room_details()
    {
        using var client = Guest();

        var room = await (await client.GetAsync("/api/hotelrooms/2", Token)).JsonAsync();

        Responses.AssertCamelCase(room);
        Assert.Equal("Green Room", room.GetProperty("name").GetString());
        Assert.Equal(120.50m, room.GetProperty("regularRate").GetDecimal());
        Assert.Equal(3, room.GetProperty("occupancy").GetInt32());
    }

    [Theory]
    [InlineData(6)]
    [InlineData(999999)]
    public async Task M2_10_an_inactive_or_missing_room_is_not_found_without_internals(int id)
    {
        using var client = Guest();

        var response = await client.GetAsync($"/api/hotelrooms/{id}", Token);

        var body = await response.JsonAsync(HttpStatusCode.NotFound);
        Assert.Equal("Room details not found", body.GetProperty("errorMessage").GetString());
        Assert.NotEmpty(Assert.Single(response.Headers.GetValues("X-Reference-Id")));
        Responses.AssertNoInternals(body.GetRawText());
    }

    [Fact]
    public async Task M2_04_an_order_is_stored_for_the_caller_with_the_price_and_flags_of_the_server()
    {
        using var client = Guest();
        var rate = await Database.ScalarAsync<decimal>(upgraded.ConnectionString,
            "SELECT RegularRate FROM HotelRooms WHERE Id = 5");
        var session = $"cs_test_{Guid.NewGuid():N}";

        // The caller names another user, a price of 1 and a paid order. None of it counts.
        var saved = await (await client.PostAsJsonAsync("/api/roomorder", new
        {
            userId = OtherGuestOrderOwner,
            stripeSessionId = session,
            roomId = 5,
            checkInDate = "2031-05-01T00:00:00",
            checkOutDate = "2031-05-03T00:00:00",
            totalCost = 1,
            isPaymentSuccessful = true,
            name = "Somebody Else",
            email = "somebody@example.test",
        }, Token)).JsonAsync();

        Responses.AssertCamelCase(saved);
        var id = saved.GetProperty("id").GetInt32();
        Assert.False(saved.GetProperty("isPaymentSuccessful").GetBoolean());
        Assert.Equal(Convert.ToInt64(rate * 2), saved.GetProperty("totalCost").GetInt64());
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM RoomOrderDetails WHERE Id = @id AND UserId = @user "
            + "AND RoomId = 5 AND IsPaymentSuccessful = 0 AND TotalCost = @cost AND Email = @email",
            ("@id", id), ("@user", GuestId), ("@cost", Convert.ToInt64(rate * 2)), ("@email", UpgradedApi.Guest)));
    }

    [Fact]
    public async Task M2_04_the_previous_paid_order_of_an_old_account_is_still_theirs()
    {
        using var client = Guest();

        var order = await (await client.PostAsync("/api/roomorder/1/verify", null, Token)).JsonAsync();

        Responses.AssertCamelCase(order);
        Assert.True(order.GetProperty("isPaymentSuccessful").GetBoolean());
        Assert.Equal(1, order.GetProperty("roomId").GetInt32());
    }

    [Fact]
    public async Task M2_04_another_guests_order_is_not_found_and_nothing_changes()
    {
        using var client = Guest();
        var before = await CountAsync("SELECT COUNT(*) FROM RoomOrderDetails WHERE Id = 3 AND IsPaymentSuccessful = 1");

        var response = await client.PostAsync("/api/roomorder/3/verify", null, Token);

        await response.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        Assert.Equal(before, await CountAsync("SELECT COUNT(*) FROM RoomOrderDetails WHERE Id = 3 AND IsPaymentSuccessful = 1"));
    }

    [Fact]
    public async Task M2_03_an_order_cannot_be_marked_paid_without_the_payment_provider()
    {
        using var client = Guest();
        var created = await (await client.PostAsJsonAsync("/api/roomorder", new
        {
            stripeSessionId = $"cs_test_{Guid.NewGuid():N}", roomId = 5, checkInDate = "2031-06-01T00:00:00",
            checkOutDate = "2031-06-02T00:00:00", name = "Gina Guest", email = UpgradedApi.Guest,
        }, Token)).JsonAsync();
        var id = created.GetProperty("id").GetInt32();

        // No Stripe key is set, so nothing can confirm the payment: the order stays unpaid.
        var response = await client.PostAsync($"/api/roomorder/{id}/verify", null, Token);

        await response.ProblemAsync(HttpStatusCode.ServiceUnavailable, "payment_unavailable");
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM RoomOrderDetails WHERE Id = @id AND IsPaymentSuccessful = 0",
            ("@id", id)));
    }

    [Fact]
    public async Task M2_03_one_payment_session_pays_one_order_only()
    {
        using var client = Guest();

        // Order 2 is the guest's, unpaid, and names the session that already paid order 1.
        var response = await client.PostAsync("/api/roomorder/2/verify", null, Token);

        await response.ProblemAsync(HttpStatusCode.Conflict, "not_allowed");
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM RoomOrderDetails WHERE Id = 2 AND IsPaymentSuccessful = 0"));
    }

    [Fact]
    public async Task M2_10_payment_without_a_Stripe_key_is_a_clear_problem()
    {
        using var client = Guest();

        var response = await client.PostAsJsonAsync("/api/stripepayment", new { productName = "Room", amount = 10 },
            Token);

        var problem = await response.ProblemAsync(HttpStatusCode.ServiceUnavailable, "payment_unavailable");
        Assert.Equal("Payment is not available right now. Please try again later.",
            problem.GetProperty("detail").GetString());
        Responses.AssertNoInternals(problem.GetRawText());
    }

    [Fact]
    public async Task M2_10_an_order_for_a_missing_room_is_not_found_and_stores_nothing()
    {
        using var client = Guest();
        var before = await CountAsync("SELECT COUNT(*) FROM RoomOrderDetails");

        var response = await client.PostAsJsonAsync("/api/roomorder", new
        {
            stripeSessionId = "s", roomId = 999999, checkInDate = "2031-05-01T00:00:00",
            checkOutDate = "2031-05-02T00:00:00", name = "Gina Guest", email = UpgradedApi.Guest,
        }, Token);

        var problem = await response.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        Responses.AssertNoInternals(problem.GetRawText());
        Assert.Equal(before, await CountAsync("SELECT COUNT(*) FROM RoomOrderDetails"));
    }

    [Fact]
    public async Task M2_10_an_over_long_payment_session_id_is_a_validation_problem_and_stores_nothing()
    {
        using var client = Guest();

        var before = await CountAsync("SELECT COUNT(*) FROM RoomOrderDetails");

        // The app refuses it before the database can fail on the column length.
        var response = await client.PostAsJsonAsync("/api/roomorder", new
        {
            stripeSessionId = new string('s', 300), roomId = 5, checkInDate = "2031-05-01T00:00:00",
            checkOutDate = "2031-05-02T00:00:00", name = "Gina Guest", email = UpgradedApi.Guest,
        }, Token);

        var problem = await response.ProblemAsync(HttpStatusCode.BadRequest, "validation_failed");
        Responses.AssertNoInternals(problem.GetRawText());
        Assert.Equal(before, await CountAsync("SELECT COUNT(*) FROM RoomOrderDetails"));
    }

    private Task<int> CountAsync(string sql, params (string, object)[] parameters) =>
        Database.ScalarAsync<int>(upgraded.ConnectionString, sql, parameters);
}
