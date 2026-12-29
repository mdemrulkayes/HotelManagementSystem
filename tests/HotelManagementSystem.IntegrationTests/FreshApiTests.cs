using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using HotelManagementSystem.IntegrationTests.Infrastructure;
using Microsoft.IdentityModel.Tokens;

namespace HotelManagementSystem.IntegrationTests;

/// <summary>AC-M7-01, AC-M2-10, AC-M2-11: the API on a database that setup has just created.</summary>
public sealed class FreshApiTests(FreshApi fresh) : IClassFixture<FreshApi>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string SignedIn(string subject) => LocalProvider.Primary.Token(subject,
        $"{subject}@example.test", name: "Test Person");

    [Fact]
    public async Task M7_01_an_empty_hotel_lists_no_rooms_and_is_healthy()
    {
        using var client = fresh.Api.CreateHttpsClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready", Token)).StatusCode);
        var rooms = await (await client.GetAsync("/api/rooms?checkIn=2031-05-01&checkOut=2031-05-03&guests=1", Token)).JsonAsync();
        Assert.Equal(0, rooms.GetProperty("rooms").GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task S4_02_an_empty_hotel_searches_to_nothing_and_says_that_no_room_exists()
    {
        using var client = fresh.Api.CreateHttpsClient();

        var result = await (await client.GetAsync("/api/rooms?checkIn=2031-05-01&checkOut=2031-05-03&guests=1", Token)).JsonAsync();
        var options = await (await client.GetAsync("/api/search-options", Token)).JsonAsync();

        Assert.False(result.GetProperty("anyRoomsExist").GetBoolean());
        Assert.Equal(0, result.GetProperty("rooms").GetProperty("totalCount").GetInt32());
        Assert.Equal(0, result.GetProperty("rooms").GetProperty("items").GetArrayLength());
        Assert.Equal(0, options.GetProperty("hotels").GetArrayLength());
    }

    [Theory]
    [InlineData("GET", "/api/me")]
    [InlineData("PUT", "/api/me/phone")]
    [InlineData("GET", "/api/rooms/1")]
    [InlineData("GET", "/api/rooms/1/quote?checkIn=2031-05-01&checkOut=2031-05-03&guests=1")]
    [InlineData("POST", "/api/bookings")]
    [InlineData("GET", "/api/bookings")]
    [InlineData("GET", "/api/bookings/1")]
    [InlineData("POST", "/api/bookings/1/check-payment")]
    [InlineData("POST", "/api/bookings/1/abandon")]
    [InlineData("POST", "/api/bookings/1/cancel")]
    [InlineData("POST", "/api/bookings/1/review")]
    public async Task ID_03_a_protected_endpoint_refuses_every_bad_token_as_a_problem(string method, string path)
    {
        var provider = LocalProvider.Primary;
        var otherKey = new RsaSecurityKey(RSA.Create(2048)) { KeyId = provider.SigningKey.KeyId };
        string?[] tokens =
        [
            null,
            "not-a-token",
            // Signed with a key the API does not hold.
            provider.Token("x", "x@example.test", signingKey: otherKey),
            // Another audience: for example an ID token, whose audience is the client.
            provider.Token("x", "x@example.test", audience: "hms-guest"),
            provider.Token("x", "x@example.test", lifetime: TimeSpan.FromMinutes(-5)),
            // An issuer that is not configured.
            provider.Token("x", "x@example.test", issuer: "https://elsewhere.example.test/realm"),
        ];
        using var client = fresh.Api.CreateHttpsClient();
        // Other tests of this class sign people in, in any order: what counts is that a refused token adds nobody.
        var usersBefore = await Database.ScalarAsync<int>(fresh.ConnectionString, "SELECT COUNT(*) FROM Users");

        foreach (var token in tokens)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path)
            {
                Content = method is "POST" or "PUT" ? JsonContent.Create(new { id = 1, phone = "12345" }) : null,
            };
            if (token is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            var response = await client.SendAsync(request, Token);

            var problem = await response.ProblemAsync(HttpStatusCode.Unauthorized, "unauthenticated");
            Responses.AssertNoInternals(problem.GetRawText());
            Assert.Contains(response.Headers.WwwAuthenticate, h => h.Scheme == "Bearer");
        }

        Assert.Equal(usersBefore, await Database.ScalarAsync<int>(fresh.ConnectionString, "SELECT COUNT(*) FROM Users"));
    }

    [Fact]
    public async Task M2_10_invalid_input_is_a_validation_problem_with_camelCase_field_names()
    {
        using var client = fresh.Api.ClientFor(SignedIn("validation"));

        var response = await client.PutAsJsonAsync("/api/me/phone", new { phone = "not a number" }, Token);

        var problem = await response.ProblemAsync(HttpStatusCode.BadRequest, "validation_failed");
        Responses.AssertNoInternals(problem.GetRawText());
        // Architecture 5.1: errors is "camelCase field -> messages".
        Assert.Equal(["phone"], problem.GetProperty("errors").EnumerateObject().Select(p => p.Name));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{ "phone": 12 }""")]
    [InlineData("""{ "phone": [] }""")]
    public async Task M2_10_an_unreadable_body_is_a_problem_without_internals(string body)
    {
        using var client = fresh.Api.ClientFor(SignedIn("unreadable"));

        var response = await client.PutAsync("/api/me/phone",
            new StringContent(body, System.Text.Encoding.UTF8, "application/json"), Token);

        var problem = await response.ProblemAsync(HttpStatusCode.BadRequest, "validation_failed");
        Responses.AssertNoInternals(problem.GetRawText());
    }

    [Fact]
    public async Task M2_10_an_unknown_route_is_a_problem_with_a_reference()
    {
        using var client = fresh.Api.CreateHttpsClient();

        var response = await client.GetAsync("/api/nothing-here", Token);

        await response.ProblemAsync(HttpStatusCode.NotFound, "not_found");
    }

    [Theory]
    [InlineData(ApiFactory.Origin)]
    [InlineData(ApiFactory.SecondOrigin)]
    public async Task M2_11_a_configured_origin_may_call_and_read_the_reference(string origin)
    {
        using var client = fresh.Api.CreateHttpsClient();

        var preflight = await PreflightAsync(client, origin);
        Assert.Equal(origin, Assert.Single(preflight.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Contains("authorization",
            string.Join(',', preflight.Headers.GetValues("Access-Control-Allow-Headers")),
            StringComparison.OrdinalIgnoreCase);

        var response = await GetFromAsync(client, origin);
        Assert.Equal(origin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Contains("X-Reference-Id",
            string.Join(',', response.Headers.GetValues("Access-Control-Expose-Headers")));
    }

    [Theory]
    [InlineData("http://evil.example.test")]
    [InlineData("http://guest.example.test:5104")]
    [InlineData("https://guest.example.test:5103")]
    [InlineData("http://guest.example.test.evil.test:5103")]
    [InlineData("http://second.example.test")]
    [InlineData("null")]
    public async Task M2_11_any_other_origin_is_refused(string origin)
    {
        using var client = fresh.Api.CreateHttpsClient();

        var preflight = await PreflightAsync(client, origin);
        var response = await GetFromAsync(client, origin);

        Assert.False(preflight.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    private static async Task<HttpResponseMessage> PreflightAsync(HttpClient client, string origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/bookings");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
        return await client.SendAsync(request, Token);
    }

    private static async Task<HttpResponseMessage> GetFromAsync(HttpClient client, string origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/search-options");
        request.Headers.Add("Origin", origin);
        return await client.SendAsync(request, Token);
    }
}
