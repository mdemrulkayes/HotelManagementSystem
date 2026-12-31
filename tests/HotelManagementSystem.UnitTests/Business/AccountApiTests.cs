using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Common.Contracts.Accounts;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;

namespace HotelManagementSystem.UnitTests.Business;

public sealed class AccountApiTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_public_configuration_names_the_providers_and_nothing_else()
    {
        await using var host = TestSignIn.Host();
        using var client = TestSignIn.Client(host);

        var body = await client.GetStringAsync("/api/config", Token);

        using var json = JsonDocument.Parse(body);
        var provider = Assert.Single(json.RootElement.GetProperty("providers").EnumerateArray());
        Assert.Equal(["key", "displayName", "authority", "clientId", "scopes", "supportsRegistration"],
            provider.EnumerateObject().Select(p => p.Name));
        Assert.Equal("hms-guest", provider.GetProperty("clientId").GetString());
        Assert.Equal(3, provider.GetProperty("scopes").GetArrayLength());
    }

    [Theory]
    [InlineData("GET", "/api/me")]
    [InlineData("PUT", "/api/me/phone")]
    [InlineData("POST", "/api/bookings")]
    [InlineData("GET", "/api/bookings/1")]
    [InlineData("POST", "/api/bookings/1/check-payment")]
    [InlineData("POST", "/api/bookings/1/abandon")]
    public async Task An_anonymous_caller_is_refused(string method, string path)
    {
        await using var host = TestSignIn.Host();
        using var client = TestSignIn.Client(host);

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path), Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("guest-1", "Admin")]
    [InlineData("unlinked-1", "User")]
    public async Task Ordering_needs_a_linked_guest(string subject, string role)
    {
        await using var host = TestSignIn.Host();
        using var client = TestSignIn.Client(host, subject, role);

        foreach (var path in new[] { "/api/bookings", "/api/bookings/1/check-payment", "/api/bookings/1/abandon" })
        {
            var response = await client.PostAsJsonAsync(path, new { }, Token);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("/api/account/signin")]
    [InlineData("/api/account/signup")]
    [InlineData("/api/account/signinwithfacebook")]
    [InlineData("/api/account/refresh")]
    [InlineData("/api/roomorder")]
    [InlineData("/api/roomorder/1/verify")]
    [InlineData("/api/stripepayment")]
    [InlineData("/api/hotelrooms")]
    public async Task The_old_endpoints_are_gone(string path)
    {
        await using var host = TestSignIn.Host();
        using var client = TestSignIn.Client(host, "guest-1");

        var response = await client.PostAsJsonAsync(path, new { }, Token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_caller_reads_and_changes_only_their_own_profile()
    {
        await using var database = await SqlDatabase.CreateAsync();
        await using var host = TestSignIn.Host(database.ConnectionString);
        using var ann = TestSignIn.Client(host, "ann", AppRoles.Developer);
        using var bob = TestSignIn.Client(host, "bob");

        var saved = await ann.PutAsJsonAsync("/api/me/phone", new UpdatePhoneRequest("555 0100"), Token);
        var bad = await ann.PutAsJsonAsync("/api/me/phone", new UpdatePhoneRequest("x"), Token);
        var me = await ann.GetFromJsonAsync<JsonElement>("/api/me", Token);
        var other = await bob.GetFromJsonAsync<JsonElement>("/api/me", Token);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(ErrorCodes.ValidationFailed,
            (await bad.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("code").GetString());
        Assert.Equal("555 0100", me.GetProperty("phone").GetString());
        Assert.Equal("ok", me.GetProperty("linkStatus").GetString());
        Assert.Equal("Developer", Assert.Single(me.GetProperty("roles").EnumerateArray()).GetString());
        Assert.Equal("ann@example.test", me.GetProperty("email").GetString());
        Assert.Equal(JsonValueKind.Null, other.GetProperty("phone").ValueKind);
    }
}
