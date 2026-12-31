using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using HotelManagementSystem.IntegrationTests.Infrastructure;

namespace HotelManagementSystem.IntegrationTests;

/// <summary>
/// AC-M2-03, AC-ID-04, AC-ID-07, AC-S3-01: every endpoint of this slice against every kind of caller, as one table
/// (requirements section 4). The tokens are signed by a local key; the bearer handler, the policies, the account rules
/// and the database are the real ones.
/// </summary>
public sealed class PermissionMatrixTests(FreshApi fresh) : IClassFixture<FreshApi>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private const string Anonymous = "anonymous";
    private const string User = "user";
    private const string Developer = "developer";
    private const string Admin = "admin";
    private const string NoRole = "no-role";
    private const string UnmappedRole = "unmapped-role";
    private const string SelfClaimed = "self-claimed-hms-claims";
    private const string Unlinked = "unlinked";

    private static readonly string[] Actors =
        [Anonymous, User, Developer, Admin, NoRole, UnmappedRole, SelfClaimed, Unlinked];

    // What a signed-in caller is: a guest who may book (User, Developer), or not.
    private static readonly string[] Guests = [User, Developer, NoRole, UnmappedRole, SelfClaimed];

    /// <summary>Method, path, body, and the expected answer of each caller.</summary>
    private sealed record Endpoint(string Method, string Path, object? Body,
        Func<string, (HttpStatusCode Status, string? Code)> Expect);

    private static (HttpStatusCode, string?) Ok(string _) => (HttpStatusCode.OK, null);

    /// <summary>A Guest endpoint: users and developers in, everybody else refused.</summary>
    private static Func<string, (HttpStatusCode, string?)> GuestOnly(HttpStatusCode forGuests, string? code) =>
        actor => actor switch
        {
            Anonymous => (HttpStatusCode.Unauthorized, "unauthenticated"),
            Admin => (HttpStatusCode.Forbidden, "forbidden"),
            Unlinked => (HttpStatusCode.Forbidden, "account_not_linked"),
            _ => (forGuests, code),
        };

    private static readonly Endpoint[] Endpoints =
    [
        // E1: public.
        new("GET", "/api/config", null, Ok),
        // E2: any signed-in person, linked or not.
        new("GET", "/api/me", null, actor => actor == Anonymous ? (HttpStatusCode.Unauthorized, "unauthenticated") : Ok(actor)),
        // E3: own profile for every role; an unlinked person has no profile.
        new("PUT", "/api/me/phone", new { phone = "+1 555 0100" }, actor => actor switch
        {
            Anonymous => (HttpStatusCode.Unauthorized, "unauthenticated"),
            Unlinked => (HttpStatusCode.Forbidden, "account_not_linked"),
            _ => (HttpStatusCode.OK, null),
        }),
        // E4, E5: public, whoever asks (E5 needs dates and guests). E6: User and Developer only; room 1 does not exist here, so a guest gets the problem shape.
        new("GET", "/api/search-options", null, Ok),
        new("GET", "/api/rooms?checkIn=2031-05-01&checkOut=2031-05-03&guests=1", null, Ok),
        new("GET", "/api/rooms?checkIn=2031-05-01&checkOut=2031-05-03&guests=2&maxRate=500&amenityIds=1&amenityIds=2", null, Ok),
        new("GET", "/api/rooms/1", null, GuestOnly(HttpStatusCode.NotFound, "not_found")),
        // E17: nothing is stored here, so everybody gets the same problem; the file itself is covered by ImageServingTests.
        new("GET", "/images/none.png", null, actor => (HttpStatusCode.NotFound, "not_found")),
        // E7 quote and E9 to E14: User and Developer only (an admin and an unlinked person are refused). The hotel has
        // no room and no booking, so a guest meets "not found" in the problem shape, and the list is empty.
        new("GET", "/api/rooms/1/quote?checkIn=2031-05-01&checkOut=2031-05-03&guests=1", null,
            GuestOnly(HttpStatusCode.NotFound, "not_found")),
        new("POST", "/api/bookings", new { roomId = 999999, checkIn = "2031-05-01", checkOut = "2031-05-03", guests = 1 },
            GuestOnly(HttpStatusCode.NotFound, "not_found")),
        new("GET", "/api/bookings", null, GuestOnly(HttpStatusCode.OK, null)),
        new("GET", "/api/bookings/1", null, GuestOnly(HttpStatusCode.NotFound, "not_found")),
        new("POST", "/api/bookings/1/check-payment", null, GuestOnly(HttpStatusCode.NotFound, "not_found")),
        new("POST", "/api/bookings/1/abandon", null, GuestOnly(HttpStatusCode.NotFound, "not_found")),
        new("POST", "/api/bookings/1/cancel", null, GuestOnly(HttpStatusCode.NotFound, "not_found")),
        // E8: public; room 1 does not exist here, so everybody gets the same problem. E15: User and Developer only.
        new("GET", "/api/rooms/1/reviews", null, actor => (HttpStatusCode.NotFound, "not_found")),
        new("POST", "/api/bookings/1/review", new { stars = 5, text = "A quiet and clean room." },
            GuestOnly(HttpStatusCode.NotFound, "not_found")),
        // E16: open to everybody (Stripe has no token). This stack has no webhook secret, so it answers 503 to all.
        new("POST", "/api/payments/stripe-webhook", new { }, _ => (HttpStatusCode.ServiceUnavailable, "payment_unavailable")),
    ];

    public static IEnumerable<TheoryDataRow<string, string, string>> Cells() =>
        from endpoint in Endpoints
        from actor in Actors
        select new TheoryDataRow<string, string, string>(actor, endpoint.Method, endpoint.Path)
        {
            TestDisplayName = $"M2_03_{endpoint.Method} {endpoint.Path} as {actor}",
        };

    [Theory]
    [MemberData(nameof(Cells))]
    public async Task M2_03_each_caller_gets_the_answer_of_the_permission_table(string actor, string method, string path)
    {
        var endpoint = Endpoints.Single(e => e.Method == method && e.Path == path);
        var (status, code) = endpoint.Expect(actor);
        using var client = fresh.Api.ClientFor(await TokenAsync(actor));
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = endpoint.Body is null ? null : JsonContent.Create(endpoint.Body),
        };

        var response = await client.SendAsync(request, Token);

        var body = await response.Content.ReadAsStringAsync(Token);
        Assert.True(status == response.StatusCode, $"{method} {path} as {actor}: expected {(int)status}, got {(int)response.StatusCode}: {body}");
        if (code is not null)
            await response.ProblemAsync(status, code);
        Responses.AssertNoInternals(body);
    }

    [Fact]
    public async Task ID_04_roles_come_from_the_provider_claim_only()
    {
        var expected = new Dictionary<string, string[]>
        {
            [User] = ["User"],
            [Developer] = ["Developer"],
            [Admin] = ["Admin"],
            // No role, a value that is not an application role, a different case and a role claim the token made up
            // for itself: all of them are only User.
            [NoRole] = ["User"],
            [UnmappedRole] = ["User"],
            [SelfClaimed] = ["User"],
        };

        foreach (var (actor, roles) in expected)
        {
            using var client = fresh.Api.ClientFor(await TokenAsync(actor));

            var me = await (await client.GetAsync("/api/me", Token)).JsonAsync();

            Assert.Equal("ok", me.GetProperty("linkStatus").GetString());
            Assert.Equal(roles, me.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        }
    }

    [Fact]
    public async Task ID_04_a_role_given_at_the_provider_applies_to_the_next_token()
    {
        const string Subject = "promoted";
        using var before = fresh.Api.ClientFor(LocalProvider.Primary.Token(Subject, "promoted@example.test"));
        using var after = fresh.Api.ClientFor(LocalProvider.Primary.Token(Subject, "promoted@example.test",
            roles: ["Admin"]));

        var first = await (await before.GetAsync("/api/me", Token)).JsonAsync();
        var second = await (await after.GetAsync("/api/me", Token)).JsonAsync();
        var third = await (await before.GetAsync("/api/me", Token)).JsonAsync();

        Assert.Equal(["User"], first.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal(["Admin"], second.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        // A role is never stored: an old token that does not say it gets no more than it says.
        Assert.Equal(["User"], third.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
    }

    [Fact]
    public async Task ID_04_a_provider_may_map_its_own_role_names()
    {
        var provider = new LocalProvider("mapped", new Dictionary<string, string>
        {
            ["hotel-staff"] = "Admin", ["hotel-dev"] = "Developer",
        });
        await using var api = new ApiFactory(fresh.ConnectionString, [provider]);
        using var staff = api.ClientFor(provider.Token("mapped-staff", roles: ["hotel-staff"]));
        // Once roles are mapped, the application's own names grant nothing.
        using var literal = api.ClientFor(provider.Token("mapped-literal", roles: ["Admin"]));

        var mapped = await (await staff.GetAsync("/api/me", Token)).JsonAsync();
        var plain = await (await literal.GetAsync("/api/me", Token)).JsonAsync();

        Assert.Equal(["Admin"], mapped.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal(["User"], plain.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
    }

    [Theory]
    [InlineData("POST", "/api/account/signin")]
    [InlineData("POST", "/api/account/signup")]
    [InlineData("POST", "/api/account/refresh")]
    [InlineData("POST", "/api/account/confirmemail")]
    [InlineData("POST", "/api/account/sendresetpasswordlink")]
    [InlineData("POST", "/api/account/resetpassword")]
    [InlineData("POST", "/api/account/changepassword")]
    [InlineData("POST", "/api/account/facebooklogin")]
    [InlineData("GET", "/api/account/signin")]
    [InlineData("POST", "/api/roomorder")]
    [InlineData("POST", "/api/roomorder/1/verify")]
    [InlineData("POST", "/api/roomorder/mark_payment_successful")]
    [InlineData("POST", "/api/stripepayment")]
    [InlineData("GET", "/api/hotelrooms")]
    [InlineData("GET", "/api/hotelrooms/1")]
    [InlineData("POST", "/api/hotelrooms/mark_as_booked")]
    public async Task ID_07_a_removed_endpoint_changes_nothing_for_anybody(string method, string path)
    {
        var rooms = await Database.ScalarAsync<int>(fresh.ConnectionString, "SELECT COUNT(*) FROM HotelRooms");
        var users = await Database.ScalarAsync<int>(fresh.ConnectionString, "SELECT COUNT(*) FROM Users");
        var orders = await Database.ScalarAsync<int>(fresh.ConnectionString, "SELECT COUNT(*) FROM Bookings");

        foreach (var actor in new[] { Anonymous, User, Admin })
        {
            using var client = fresh.Api.ClientFor(await TokenAsync(actor));
            using var request = new HttpRequestMessage(new HttpMethod(method), path)
            {
                Content = JsonContent.Create(new { id = 1, userName = "a@example.test", password = "Secret!Pass1" }),
            };

            var response = await client.SendAsync(request, Token);

            // "Not found", also for a caller without a token: a missing endpoint is not a secret to protect. A path
            // that only exists for another method is refused as such, and still does nothing.
            Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed
                    || (actor == Anonymous && response.StatusCode == HttpStatusCode.Unauthorized),
                $"{method} {path} as {actor}: {(int)response.StatusCode}");
            Assert.False(response.Headers.Contains("Set-Cookie"));
            Assert.DoesNotContain("token", await response.Content.ReadAsStringAsync(Token),
                StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(rooms, await Database.ScalarAsync<int>(fresh.ConnectionString, "SELECT COUNT(*) FROM HotelRooms"));
        Assert.Equal(orders, await Database.ScalarAsync<int>(fresh.ConnectionString, "SELECT COUNT(*) FROM Bookings"));
        // Signing in as User and Admin made accounts, and nothing else did.
        Assert.True(await Database.ScalarAsync<int>(fresh.ConnectionString, "SELECT COUNT(*) FROM Users") >= users);
    }

    [Fact]
    public async Task S3_01_phone_is_saved_persists_and_can_be_cleared_but_name_and_email_are_read_only()
    {
        const string Email = "profile@example.test";
        using var client = fresh.Api.ClientFor(LocalProvider.Primary.Token("profile-sub", Email, name: "Pat Provider"));

        var saved = await (await client.PutAsJsonAsync("/api/me/phone", new
        {
            phone = " +1 (555) 010-0100 ", name = "Hacker", email = "hacker@example.test", roles = new[] { "Admin" },
        }, Token)).JsonAsync();

        Assert.Equal("+1 (555) 010-0100", saved.GetProperty("phone").GetString());
        Assert.Equal("Pat Provider", saved.GetProperty("name").GetString());
        Assert.Equal(Email, saved.GetProperty("email").GetString());
        Assert.Equal(["User"], saved.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        // The page opens the provider's account page from here.
        Assert.Equal(LocalProvider.Primary.Authority + "/account", saved.GetProperty("accountUrl").GetString());
        Assert.Equal(1, await Database.ScalarAsync<int>(fresh.ConnectionString,
            "SELECT COUNT(*) FROM Users WHERE Email = @e AND PhoneNumber = N'+1 (555) 010-0100' AND Name = N'Pat Provider'",
            ("@e", Email)));

        // Persists: a new token for the same person reads it back.
        using var again = fresh.Api.ClientFor(LocalProvider.Primary.Token("profile-sub", Email, name: "Pat Provider"));
        var read = await (await again.GetAsync("/api/me", Token)).JsonAsync();
        Assert.Equal("+1 (555) 010-0100", read.GetProperty("phone").GetString());

        var cleared = await (await again.PutAsJsonAsync("/api/me/phone", new { phone = "" }, Token)).JsonAsync();
        Assert.Equal(JsonValueKindNull, cleared.GetProperty("phone").ValueKind);
    }

    private const System.Text.Json.JsonValueKind JsonValueKindNull = System.Text.Json.JsonValueKind.Null;

    [Fact]
    public async Task ID_08_the_public_configuration_names_each_provider_and_no_secret()
    {
        using var client = fresh.Api.CreateHttpsClient();

        var config = await (await client.GetAsync("/api/config", Token)).JsonAsync();

        Responses.AssertCamelCase(config);
        var provider = Assert.Single(config.GetProperty("providers").EnumerateArray());
        Assert.Equal(["authority", "clientId", "displayName", "key", "scopes", "supportsRegistration"],
            provider.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("local", provider.GetProperty("key").GetString());
        Assert.Equal("hms-guest", provider.GetProperty("clientId").GetString());
        Assert.Equal(LocalProvider.Primary.Authority, provider.GetProperty("authority").GetString());
        Assert.DoesNotContain("hms-admin", config.GetRawText());
    }

    private async Task<string?> TokenAsync(string actor)
    {
        var provider = LocalProvider.Primary;
        // One account per kind of caller, made on the first call. Subjects never change, so later calls find them.
        var email = $"{actor}@example.test";
        switch (actor)
        {
            case Anonymous:
                return null;
            case Unlinked:
                // An old account of that address that the provider does not vouch for: no link, nothing created.
                if (await Database.ScalarAsync<int>(fresh.ConnectionString,
                        "SELECT COUNT(*) FROM Users WHERE Email = @e", ("@e", email)) == 0)
                    await Database.AddLegacyAccountAsync(fresh.ConnectionString, email, confirmed: true);
                return provider.Token("sub-" + actor, email, emailVerified: false);
            case SelfClaimed:
                return provider.Token("sub-" + actor, email, extraClaims:
                [
                    new Claim("hms:role", "Admin"), new Claim("hms:uid", "somebody-else"), new Claim("hms:link", "Ok"),
                ]);
            case User or Developer or Admin:
                return provider.Token("sub-" + actor, email, roles: [char.ToUpper(actor[0]) + actor[1..]]);
            case UnmappedRole:
                return provider.Token("sub-" + actor, email, roles: ["admin", "Superuser", "ADMIN"]);
            default:
                return provider.Token("sub-" + actor, email);
        }
    }
}
