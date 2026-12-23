using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HotelManagementSystem.IntegrationTests.Infrastructure;

namespace HotelManagementSystem.IntegrationTests;

/// <summary>
/// AC-M7-01, AC-M6-04: the existing endpoints answer in camelCase on an upgraded database. Behaviour that later
/// slices remove (client-set payment flags, mark_as_booked) is only smoke tested, as baseline.md records it.
/// Tests add rows but none changes what another reads.
/// </summary>
public sealed class UpgradedApiTests(UpgradedApi upgraded) : IClassFixture<UpgradedApi>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Task<HttpClient> GuestAsync() => upgraded.Api.SignedInClientAsync(UpgradedApi.Guest, UpgradedApi.Password);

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
        using var client = await GuestAsync();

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
        using var client = await GuestAsync();

        var response = await client.GetAsync($"/api/hotelrooms/{id}", Token);

        var body = await response.JsonAsync(HttpStatusCode.NotFound);
        Assert.Equal("Room details not found", body.GetProperty("errorMessage").GetString());
        Assert.NotEmpty(Assert.Single(response.Headers.GetValues("X-Reference-Id")));
        Responses.AssertNoInternals(body.GetRawText());
    }

    [Fact]
    public async Task M7_01_an_old_account_signs_in_with_its_old_password_and_refreshes()
    {
        using var client = upgraded.Api.CreateHttpsClient();

        var user = await (await client.PostAsJsonAsync("/api/account/signin",
            new { userName = "guest2@example.test", password = UpgradedApi.Password }, Token)).JsonAsync();

        Responses.AssertCamelCase(user);
        Assert.Equal("guest2@example.test", user.GetProperty("email").GetString());
        Assert.Equal("User", user.GetProperty("role").GetString());

        var refreshed = await (await client.PostAsJsonAsync("/api/account/refresh", new
        {
            expiredToken = user.GetProperty("token").GetString(),
            refreshToken = user.GetProperty("refreshToken").GetString(),
        }, Token)).JsonAsync();

        Responses.AssertCamelCase(refreshed);
    }

    [Theory]
    [InlineData("guest@example.test", "Wrong!Pass1", "Username and password does not match")]
    [InlineData("nobody@example.test", "Wrong!Pass1", "Username and password does not match")]
    [InlineData("gone@example.test", "Demo!Pass1", "Username and password does not match")]
    [InlineData("unconfirmed@example.test", "Demo!Pass1",
        "User Email is not confirmed. Please check your email to confirm")]
    public async Task M7_01_a_refused_sign_in_says_why_and_gives_no_token(string email, string password,
        string message)
    {
        using var client = upgraded.Api.CreateHttpsClient();

        var body = await (await client.PostAsJsonAsync("/api/account/signin", new { userName = email, password },
            Token)).JsonAsync(HttpStatusCode.BadRequest);

        Responses.AssertCamelCase(body);
        Assert.Equal(message, body.GetProperty("errorMessage").GetString());
        Assert.False(body.TryGetProperty("token", out _));
    }

    [Fact]
    public async Task M7_01_an_order_is_stored_and_marked_paid()
    {
        using var client = await GuestAsync();
        var session = $"cs_test_{Guid.NewGuid():N}";
        var order = new
        {
            userId = "615ee723-8857-4d9b-a1e8-9d77511f888b",
            stripeSessionId = session,
            roomId = 5,
            checkInDate = "2031-05-01T00:00:00",
            checkOutDate = "2031-05-03T00:00:00",
            totalCost = 160,
            name = "Gwen Guest",
            email = UpgradedApi.Guest,
        };

        var saved = await (await client.PostAsJsonAsync("/api/roomorder", order, Token)).JsonAsync();

        Responses.AssertCamelCase(saved);
        var id = saved.GetProperty("id").GetInt32();
        Assert.False(saved.GetProperty("isPaymentSuccessful").GetBoolean());
        Assert.Equal(160, saved.GetProperty("totalCost").GetInt64());
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM RoomOrderDetails WHERE Id = @id "
            + "AND RoomId = 5 AND TotalCost = 160 AND IsPaymentSuccessful = 0", ("@id", id)));

        var paid = await (await client.PostAsJsonAsync("/api/roomorder/mark_payment_successful",
            new { id, order.userId, order.stripeSessionId, order.name, order.email }, Token)).JsonAsync();

        Responses.AssertCamelCase(paid);
        Assert.Equal(1, await CountAsync(
            "SELECT COUNT(*) FROM RoomOrderDetails WHERE Id = @id AND IsPaymentSuccessful = 1", ("@id", id)));
    }

    [Fact]
    public async Task M7_01_mark_as_booked_sets_the_flag()
    {
        using var client = await GuestAsync();

        var result = await (await client.PostAsJsonAsync("/api/hotelrooms/mark_as_booked",
            new { id = 4, name = "Injected Room", details = "d" }, Token)).JsonAsync();

        Responses.AssertCamelCase(result);
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM HotelRooms WHERE Id = 4 AND IsBooked = 1"));
    }

    [Fact]
    public async Task M2_10_payment_without_a_Stripe_key_is_a_clear_problem()
    {
        using var client = await GuestAsync();

        var response = await client.PostAsJsonAsync("/api/stripepayment", new { productName = "Room", amount = 10 },
            Token);

        var problem = await response.ProblemAsync(HttpStatusCode.ServiceUnavailable, "payment_unavailable");
        Assert.Equal("Payment is not available right now. Please try again later.",
            problem.GetProperty("detail").GetString());
        Responses.AssertNoInternals(problem.GetRawText());
    }

    [Fact]
    public async Task M2_10_a_database_rule_failure_is_generic_for_the_caller_and_logged_under_the_reference()
    {
        using var client = await GuestAsync();

        var response = await client.PostAsJsonAsync("/api/roomorder", new
        {
            userId = "u", stripeSessionId = "s", roomId = 999999, checkInDate = "2031-05-01T00:00:00",
            checkOutDate = "2031-05-02T00:00:00", totalCost = 1, name = "n", email = "e@example.test",
        }, Token);

        var problem = await response.ProblemAsync(HttpStatusCode.InternalServerError, "server_error");
        Assert.Equal("Something went wrong.", problem.GetProperty("detail").GetString());
        Responses.AssertNoInternals(problem.GetRawText());
        var reference = problem.GetProperty("referenceId").GetString()!;
        Assert.Contains(upgraded.Api.Log.Entries, e => e.Message.Contains(reference) && e.Exception is not null);
    }

    private Task<int> CountAsync(string sql, params (string, object)[] parameters) =>
        Database.ScalarAsync<int>(upgraded.ConnectionString, sql, parameters);
}
