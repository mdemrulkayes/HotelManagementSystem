using System.Net;
using System.Net.Http.Json;
using HotelManagementSystem.IntegrationTests.Infrastructure;

namespace HotelManagementSystem.IntegrationTests;

/// <summary>
/// AC-ID-04 to AC-ID-07, AC-M2-04: what a first sign-in does to the old accounts of an upgraded database
/// (architecture 4.5). Each test uses accounts of its own, so the order does not matter.
/// </summary>
public sealed class AccountLinkingTests(UpgradedApi upgraded) : IClassFixture<UpgradedApi>
{
    private const string Guest2Id = "7f0d22e7-eb76-4131-9937-3a4c31790968";
    private const string DeveloperAccountId = "995aaae6-00c2-4177-8a51-58f6538b818a";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static LocalProvider Local => LocalProvider.Primary;

    private Task<int> CountAsync(string sql, params (string, object)[] parameters) =>
        Database.ScalarAsync<int>(upgraded.ConnectionString, sql, parameters);

    private static async Task<string> LinkStatusAsync(HttpClient client) =>
        (await (await client.GetAsync("/api/me", Token)).JsonAsync()).GetProperty("linkStatus").GetString()!;

    [Fact]
    public async Task ID_05_an_old_account_is_joined_by_a_verified_email_and_keeps_its_bookings()
    {
        var users = await CountAsync("SELECT COUNT(*) FROM Users");
        // The address differs in case only, as an address does.
        using var client = upgraded.Api.ClientFor(Local.Token("sub-of-gus", "GUEST2@Example.Test", name: "Gus G."));

        var me = await (await client.GetAsync("/api/me", Token)).JsonAsync();

        Assert.Equal("ok", me.GetProperty("linkStatus").GetString());
        Assert.Equal("Gus G.", me.GetProperty("name").GetString());
        Assert.Equal(users, await CountAsync("SELECT COUNT(*) FROM Users"));
        var logins = await Database.LoginsAsync(upgraded.ConnectionString, "local");
        Assert.Equal(Guest2Id, logins["sub-of-gus"]);
        // Order 3 was paid by this account before the upgrade.
        var order = await (await client.PostAsync("/api/roomorder/3/verify", null, Token)).JsonAsync();
        Assert.True(order.GetProperty("isPaymentSuccessful").GetBoolean());

        // The next sign-in finds the link; nothing is added.
        using var again = upgraded.Api.ClientFor(Local.Token("sub-of-gus", "guest2@example.test", name: "Gus G."));
        Assert.Equal("ok", await LinkStatusAsync(again));
        Assert.Equal(users, await CountAsync("SELECT COUNT(*) FROM Users"));
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM AspNetUserLogins WHERE UserId = @id", ("@id", Guest2Id)));
        // Linking sends no mail: the provider already checked the address.
        Assert.Empty(upgraded.Api.Mail.Sent);
    }

    [Fact]
    public async Task ID_05_an_old_account_with_an_unconfirmed_address_is_joined_and_confirmed_by_the_provider()
    {
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM Users WHERE Email = N'unconfirmed@example.test' AND EmailConfirmed = 0"));
        using var client = upgraded.Api.ClientFor(Local.Token("sub-of-una", "unconfirmed@example.test"));

        Assert.Equal("ok", await LinkStatusAsync(client));

        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM Users WHERE Email = N'unconfirmed@example.test' AND EmailConfirmed = 1"));
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM Users WHERE Email = N'unconfirmed@example.test'"));
    }

    [Fact]
    public async Task ID_06_an_unverified_email_links_nothing_shows_nothing_and_is_decided_again_on_each_request()
    {
        var users = await CountAsync("SELECT COUNT(*) FROM Users");
        using var unverified = upgraded.Api.ClientFor(Local.Token("sub-of-nora", "norole@example.test",
            emailVerified: false));

        var me = await (await unverified.GetAsync("/api/me", Token)).JsonAsync();

        Assert.Equal("emailUnverified", me.GetProperty("linkStatus").GetString());
        Assert.Empty(me.GetProperty("roles").EnumerateArray());
        Assert.Equal(JsonValueKindNull, me.GetProperty("phone").ValueKind);
        await (await unverified.PostAsync("/api/roomorder/1/verify", null, Token))
            .ProblemAsync(HttpStatusCode.Forbidden, "account_not_linked");
        await (await unverified.PutAsJsonAsync("/api/me/phone", new { phone = "555 0100" }, Token))
            .ProblemAsync(HttpStatusCode.Forbidden, "account_not_linked");
        Assert.Equal(users, await CountAsync("SELECT COUNT(*) FROM Users"));
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM AspNetUserLogins WHERE LoginProvider = 'local' AND ProviderKey = 'sub-of-nora'"));

        // The owner has the address verified at the provider; the same person is joined at the next request.
        using var verified = upgraded.Api.ClientFor(Local.Token("sub-of-nora", "norole@example.test"));
        Assert.Equal("ok", await LinkStatusAsync(verified));
        Assert.Equal(users, await CountAsync("SELECT COUNT(*) FROM Users"));
    }

    private const System.Text.Json.JsonValueKind JsonValueKindNull = System.Text.Json.JsonValueKind.Null;

    [Fact]
    public async Task ID_06_an_account_joined_to_another_identity_of_the_provider_is_not_shared_with_a_second_one()
    {
        using var first = upgraded.Api.ClientFor(Local.Token("sub-dev-1", "dev@example.test"));
        using var second = upgraded.Api.ClientFor(Local.Token("sub-dev-2", "dev@example.test"));
        Assert.Equal("ok", await LinkStatusAsync(first));

        var me = await (await second.GetAsync("/api/me", Token)).JsonAsync();

        Assert.Equal("linkedElsewhere", me.GetProperty("linkStatus").GetString());
        await (await second.PostAsync("/api/roomorder/1/verify", null, Token))
            .ProblemAsync(HttpStatusCode.Forbidden, "account_not_linked");
        var logins = (await Database.LoginsAsync(upgraded.ConnectionString, "local"))
            .Where(l => l.Key.StartsWith("sub-dev-")).ToList();
        Assert.Equal(("sub-dev-1", DeveloperAccountId), (logins[0].Key, logins[0].Value));
        Assert.Single(logins);
        // The first identity is unaffected.
        Assert.Equal("ok", await LinkStatusAsync(first));
    }

    [Fact]
    public async Task ID_06_a_deleted_account_is_never_joined()
    {
        var users = await CountAsync("SELECT COUNT(*) FROM Users");
        using var client = upgraded.Api.ClientFor(Local.Token("sub-of-del", "gone@example.test"));

        Assert.Equal("linkedElsewhere", await LinkStatusAsync(client));

        Assert.Equal(users, await CountAsync("SELECT COUNT(*) FROM Users"));
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM AspNetUserLogins WHERE ProviderKey = 'sub-of-del'"));
    }

    [Fact]
    public async Task ID_02_the_same_verified_email_at_a_second_provider_reaches_the_same_account()
    {
        var other = new LocalProvider("other");
        await using var api = new ApiFactory(upgraded.ConnectionString, [Local, other]);
        var users = await CountAsync("SELECT COUNT(*) FROM Users");
        using var viaFirst = api.ClientFor(Local.Token("sub-fay-a", "fay@example.test"));
        using var viaSecond = api.ClientFor(other.Token("sub-fay-b", "fay@example.test"));

        Assert.Equal("ok", await LinkStatusAsync(viaFirst));
        var me = await (await viaSecond.GetAsync("/api/me", Token)).JsonAsync();

        Assert.Equal("ok", me.GetProperty("linkStatus").GetString());
        Assert.Equal("other", me.GetProperty("providerKey").GetString());
        Assert.Equal(users, await CountAsync("SELECT COUNT(*) FROM Users"));
        Assert.Equal(2, await CountAsync("SELECT COUNT(DISTINCT LoginProvider) FROM AspNetUserLogins WHERE UserId = '9c64ad46-639f-49b7-b097-3b02349102fd'"));
    }

    [Fact]
    public async Task ID_06_an_account_made_by_an_unverified_sign_in_cannot_be_taken_over_by_the_real_owner_or_anyone()
    {
        const string Email = "squatted@example.test";
        using var squatter = upgraded.Api.ClientFor(Local.Token("sub-squatter", Email, emailVerified: false));
        using var owner = upgraded.Api.ClientFor(Local.Token("sub-owner", Email));

        Assert.Equal("ok", await LinkStatusAsync(squatter));
        Assert.Equal("ok", await LinkStatusAsync(owner));

        // Two separate accounts: the squatter's was never a candidate for the owner's sign-in.
        var logins = await Database.LoginsAsync(upgraded.ConnectionString, "local");
        Assert.NotEqual(logins["sub-squatter"], logins["sub-owner"]);
        Assert.Equal(2, await CountAsync("SELECT COUNT(*) FROM Users WHERE Email = @e", ("@e", Email)));
    }

    [Fact]
    public async Task ID_05_first_requests_of_one_person_in_parallel_make_one_account()
    {
        const string Email = "parallel@example.test";
        var token = Local.Token("sub-parallel", Email, name: "Pat Parallel");

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var client = upgraded.Api.ClientFor(token);
            return (await client.GetAsync("/api/me", Token)).StatusCode;
        }));

        Assert.All(responses, status => Assert.Equal(HttpStatusCode.OK, status));
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM Users WHERE Email = @e", ("@e", Email)));
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM AspNetUserLogins WHERE ProviderKey = 'sub-parallel'"));
    }

    [Fact]
    public async Task ID_04_the_old_role_of_an_account_grants_nothing_and_the_token_decides()
    {
        // admin@example.test held the Admin role in the old application.
        using var withoutRole = upgraded.Api.ClientFor(Local.Token("sub-of-ada", "admin@example.test"));
        using var withRole = upgraded.Api.ClientFor(Local.Token("sub-of-ada", "admin@example.test", roles: ["Admin"]));

        var plain = await (await withoutRole.GetAsync("/api/me", Token)).JsonAsync();
        var staff = await (await withRole.GetAsync("/api/me", Token)).JsonAsync();

        Assert.Equal(["User"], plain.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal(["Admin"], staff.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM AspNetUserRoles r JOIN Role n ON n.Id = r.RoleId "
            + "WHERE r.UserId = '80828ef8-d4dd-48b4-a579-ba82724d3263' AND n.Name = 'Admin'"));
    }

    [Fact]
    public async Task M2_04_a_person_never_reaches_the_orders_of_an_account_they_are_not()
    {
        // Gus (guest2) owns order 3; Gina (guest) owns orders 1 and 2.
        using var gus = upgraded.Api.ClientFor(Local.Token("sub-of-gus", "guest2@example.test"));
        using var stranger = upgraded.Api.ClientFor(Local.Token("sub-of-stranger", "stranger@example.test"));
        Assert.Equal("ok", await LinkStatusAsync(gus));

        await (await gus.PostAsync("/api/roomorder/1/verify", null, Token)).ProblemAsync(HttpStatusCode.NotFound, "not_found");
        await (await stranger.PostAsync("/api/roomorder/3/verify", null, Token)).ProblemAsync(HttpStatusCode.NotFound, "not_found");
    }
}
