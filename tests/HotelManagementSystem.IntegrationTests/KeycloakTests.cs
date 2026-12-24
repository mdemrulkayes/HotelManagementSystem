using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using HotelManagementSystem.IntegrationTests.Infrastructure;
using Microsoft.IdentityModel.JsonWebTokens;

namespace HotelManagementSystem.IntegrationTests;

/// <summary>A provider that is a real Keycloak realm: the API downloads its metadata and keys.</summary>
internal sealed class KeycloakProvider(string key, string authority, string? metadataAddress = null) : IApiProvider
{
    public string Key => key;

    public Microsoft.IdentityModel.Protocols.IConfigurationManager<Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectConfiguration>? Metadata => null;

    public IEnumerable<KeyValuePair<string, string>> Settings()
    {
        var prefix = $"Authentication:Providers:{key}:";
        yield return new(prefix + "DisplayName", "Keycloak " + key);
        yield return new(prefix + "Authority", authority);
        if (metadataAddress is not null)
            yield return new(prefix + "MetadataAddress", metadataAddress);
        yield return new(prefix + "Audience", "hms-api");
        yield return new(prefix + "GuestClientId", "hms-guest");
        yield return new(prefix + "AdminClientId", "hms-admin");
        yield return new(prefix + "RoleClaim", "roles");
    }
}

/// <summary>A database made by the real setup, and the API on it with real Keycloak realms as providers.</summary>
public sealed class KeycloakApi(SqlServerFixture server, KeycloakFixture keycloak) : IAsyncLifetime
{
    public string ConnectionString { get; } = server.NewDatabase("HmsKeycloak");

    /// <summary>Only the realm <c>hms</c>, as provider "keycloak".</summary>
    internal ApiFactory Single { get; private set; } = null!;

    /// <summary>Both realms: <c>hms</c> as "keycloak" and <c>second</c> as "second".</summary>
    internal ApiFactory Both { get; private set; } = null!;

    /// <summary>The metadata is read at another address of the same Keycloak than the one the tokens name.</summary>
    internal ApiFactory ViaInternalAddress { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var setup = await ApiProcess.SetupAsync(ConnectionString);
        Assert.True(setup.ExitCode == 0, setup.Output);
        await keycloak.ReadyAsync();

        var first = new KeycloakProvider("keycloak", keycloak.Authority());
        var second = new KeycloakProvider("second", keycloak.Authority(KeycloakFixture.SecondRealm));
        var port = new Uri(keycloak.BaseAddress).Port;
        var internalAddress = new KeycloakProvider("keycloak", keycloak.Authority(),
            $"http://localhost:{port}/realms/{KeycloakFixture.Realm}/.well-known/openid-configuration");
        // Plain http to the provider is allowed only in Development.
        Single = new ApiFactory(ConnectionString, [first], "Development");
        Both = new ApiFactory(ConnectionString, [first, second], "Development");
        ViaInternalAddress = new ApiFactory(ConnectionString, [internalAddress], "Development");
    }

    public async ValueTask DisposeAsync()
    {
        if (Single is not null)
            await Single.DisposeAsync();
        if (Both is not null)
            await Both.DisposeAsync();
        if (ViaInternalAddress is not null)
            await ViaInternalAddress.DisposeAsync();
    }
}

/// <summary>
/// AC-ID-01 to AC-ID-04, AC-ID-10, AC-DK-03, AC-S3-04: real tokens from a real Keycloak 26.8 with the realm file of
/// the repository, accepted or refused by the real API.
/// </summary>
public sealed class KeycloakTests(KeycloakApi api, KeycloakFixture keycloak) : IClassFixture<KeycloakApi>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..24];

    private async Task<Tokens> SignInAsync(string realm, string username)
    {
        await keycloak.ReadyAsync();
        using var browser = new KeycloakBrowser(keycloak);
        return await browser.SignInAsync(realm, username, KeycloakFixture.PasswordOf(realm, username));
    }

    private static async Task<JsonElementAnswer> MeAsync(ApiFactory factory, string token)
    {
        using var client = factory.ClientFor(token);
        var response = await client.GetAsync("/api/me", Token);
        return new JsonElementAnswer(response.StatusCode, await response.Content.ReadAsStringAsync(Token));
    }

    private sealed record JsonElementAnswer(HttpStatusCode Status, string Body)
    {
        public System.Text.Json.JsonElement Json => System.Text.Json.JsonDocument.Parse(Body).RootElement;
    }

    [Fact]
    public async Task ID_03_a_real_token_of_a_user_is_accepted_with_the_role_name_and_email_of_the_realm()
    {
        var tokens = await SignInAsync(KeycloakFixture.Realm, "demo-user");

        var me = await MeAsync(api.Single, tokens.Access);

        Assert.Equal(HttpStatusCode.OK, me.Status);
        Assert.Equal("ok", me.Json.GetProperty("linkStatus").GetString());
        Assert.Equal("keycloak", me.Json.GetProperty("providerKey").GetString());
        Assert.Equal("Demo User", me.Json.GetProperty("name").GetString());
        Assert.Equal("demo-user@hms.localhost", me.Json.GetProperty("email").GetString());
        Assert.Equal(["User"], me.Json.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal(1, await Database.ScalarAsync<int>(api.ConnectionString,
            "SELECT COUNT(*) FROM Users WHERE Email = 'demo-user@hms.localhost'"));
    }

    [Fact]
    public async Task ID_04_the_admin_of_the_realm_is_an_admin_and_may_not_book()
    {
        var tokens = await SignInAsync(KeycloakFixture.Realm, "demo-admin");

        var me = await MeAsync(api.Single, tokens.Access);
        using var client = api.Single.ClientFor(tokens.Access);
        var order = await client.PostAsJsonAsync("/api/bookings", new { roomId = 1, checkIn = "2031-05-01", checkOut = "2031-05-03", guests = 1 }, Token);

        Assert.Equal(["Admin"], me.Json.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        await order.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task ID_03_an_id_token_is_refused_because_its_audience_is_the_client()
    {
        var tokens = await SignInAsync(KeycloakFixture.Realm, "demo-user");

        var accepted = await MeAsync(api.Single, tokens.Access);
        var refused = await MeAsync(api.Single, tokens.Id);

        Assert.Equal(HttpStatusCode.OK, accepted.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.Status);
        Assert.Contains("\"code\":\"unauthenticated\"", refused.Body);
        // The refused token is for hms-guest, the accepted one for hms-api.
        Assert.Contains("hms-guest", new JsonWebToken(tokens.Id).Audiences);
        Assert.Contains("hms-api", new JsonWebToken(tokens.Access).Audiences);
    }

    [Fact]
    public async Task ID_03_a_token_of_an_altered_signature_or_an_unlisted_realm_is_refused()
    {
        var tokens = await SignInAsync(KeycloakFixture.Realm, "demo-user");
        var other = await SignInAsync(KeycloakFixture.SecondRealm, "demo-user");

        // The last characters of the signature are changed.
        var altered = tokens.Access[..^6] + (tokens.Access[^6] == 'A' ? "BBBBBB" : "AAAAAA");

        Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(api.Single, altered)).Status);
        // The realm "second" is not a provider of this API.
        Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(api.Single, other.Access)).Status);
    }

    [Fact]
    public async Task ID_02_a_second_realm_works_as_a_second_provider_and_removing_its_entry_removes_it()
    {
        var email = $"{Unique("two")}@example.test";
        await keycloak.CreateUserAsync(KeycloakFixture.Realm, "two-a", email);
        await keycloak.CreateUserAsync(KeycloakFixture.SecondRealm, "two-b", email, roles: ["Developer"]);
        var first = await SignInAsync(KeycloakFixture.Realm, "two-a");
        var second = await SignInAsync(KeycloakFixture.SecondRealm, "two-b");

        var viaFirst = await MeAsync(api.Both, first.Access);
        var viaSecond = await MeAsync(api.Both, second.Access);

        Assert.Equal("keycloak", viaFirst.Json.GetProperty("providerKey").GetString());
        Assert.Equal("second", viaSecond.Json.GetProperty("providerKey").GetString());
        Assert.Equal("Developer", Assert.Single(viaSecond.Json.GetProperty("roles").EnumerateArray()).GetString());
        // The same verified address is the same person at both providers (architecture 4.5).
        Assert.Equal(1, await Database.ScalarAsync<int>(api.ConnectionString,
            "SELECT COUNT(*) FROM Users WHERE Email = @e", ("@e", email)));
        Assert.Equal(2, await Database.ScalarAsync<int>(api.ConnectionString,
            "SELECT COUNT(DISTINCT LoginProvider) FROM AspNetUserLogins l JOIN Users u ON u.Id = l.UserId WHERE u.Email = @e",
            ("@e", email)));
        // Without the entry of "second" its tokens are no longer accepted. Keycloak's own still are.
        Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(api.Single, second.Access)).Status);
        Assert.Equal(HttpStatusCode.OK, (await MeAsync(api.Single, first.Access)).Status);
    }

    [Fact]
    public async Task DK_03_the_api_reads_the_metadata_from_another_address_than_the_one_the_tokens_name()
    {
        var tokens = await SignInAsync(KeycloakFixture.Realm, "demo-user");

        var me = await MeAsync(api.ViaInternalAddress, tokens.Access);

        Assert.Equal(HttpStatusCode.OK, me.Status);
        Assert.StartsWith(keycloak.Authority(), new JsonWebToken(tokens.Access).Issuer);
    }

    [Fact]
    public async Task S3_04_a_disabled_user_cannot_renew_but_the_token_in_hand_lasts_until_it_expires()
    {
        var name = Unique("leaver");
        var id = await keycloak.CreateUserAsync(KeycloakFixture.Realm, name, $"{name}@example.test");
        await keycloak.ReadyAsync();
        using var browser = new KeycloakBrowser(keycloak);
        var tokens = await browser.SignInAsync(KeycloakFixture.Realm, name, KeycloakFixture.PasswordOf(KeycloakFixture.Realm, name));
        var renewed = await browser.RefreshAsync(KeycloakFixture.Realm, tokens.Refresh);
        Assert.Equal(HttpStatusCode.OK, renewed.Status);

        await keycloak.SetEnabledAsync(KeycloakFixture.Realm, id, false);
        var refused = await browser.RefreshAsync(KeycloakFixture.Realm, tokens.Refresh);

        Assert.Equal(HttpStatusCode.BadRequest, refused.Status);
        Assert.Equal("invalid_grant", refused.Error);
        Assert.Null(refused.Access);
        // S3-04: the loss of access takes as long as the access token lives, at most 5 minutes.
        Assert.Equal(HttpStatusCode.OK, (await MeAsync(api.Single, tokens.Access)).Status);
        var lifetime = new JsonWebToken(tokens.Access);
        Assert.InRange((lifetime.ValidTo - lifetime.IssuedAt).TotalSeconds, 1, 300);
    }

    // ---- brokered sign-in, with the realm "second" standing in for Google ----

    private static Func<KeycloakBrowser.Step, Dictionary<string, string>?> Answers(
        params (string Realm, string User, string Password)[] people) => step =>
    {
        if (step.Fields.ContainsKey("password"))
        {
            var person = people.FirstOrDefault(p => p.Realm == step.Realm);
            return person.User is null
                ? null
                : new Dictionary<string, string> { ["username"] = person.User, ["password"] = person.Password };
        }

        // "Account already exists. Add to existing account": the person chooses to link, never automatic.
        return step.Page.Contains("Add to existing account", StringComparison.OrdinalIgnoreCase)
            ? new Dictionary<string, string> { ["submitAction"] = "linkAccount" }
            : null;
    };

    [Fact]
    public async Task ID_10_a_person_of_the_stand_in_provider_signs_in_as_a_user_and_never_gets_a_role_from_it()
    {
        var name = Unique("gabi");
        var email = $"{name}@example.test";
        // At the stand-in they are an administrator. That counts for nothing at the realm hms.
        await keycloak.CreateUserAsync(KeycloakFixture.SecondRealm, name, email, roles: ["Admin"], firstName: "Gabi",
            lastName: "Google");
        using var browser = new KeycloakBrowser(keycloak);

        var tokens = await browser.SignInAsync(KeycloakFixture.Realm, name, KeycloakFixture.PasswordOf(KeycloakFixture.SecondRealm, name),
            idpHint: KeycloakFixture.BrokerAlias, extra: Answers((KeycloakFixture.SecondRealm, name,
                KeycloakFixture.PasswordOf(KeycloakFixture.SecondRealm, name))));

        var access = new JsonWebToken(tokens.Access);
        Assert.StartsWith(keycloak.Authority(KeycloakFixture.Realm), access.Issuer);
        var me = await MeAsync(api.Single, tokens.Access);
        Assert.Equal(HttpStatusCode.OK, me.Status);
        Assert.Equal("keycloak", me.Json.GetProperty("providerKey").GetString());
        Assert.Equal("Gabi Google", me.Json.GetProperty("name").GetString());
        Assert.Equal(email, me.Json.GetProperty("email").GetString());
        Assert.Equal(["User"], me.Json.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));

        // A second sign-in, in a new browser, is the same person.
        using var later = new KeycloakBrowser(keycloak);
        var again = await later.SignInAsync(KeycloakFixture.Realm, name, KeycloakFixture.PasswordOf(KeycloakFixture.SecondRealm, name),
            idpHint: KeycloakFixture.BrokerAlias, extra: Answers((KeycloakFixture.SecondRealm, name,
                KeycloakFixture.PasswordOf(KeycloakFixture.SecondRealm, name))));
        Assert.Equal(access.Subject, new JsonWebToken(again.Access).Subject);
        Assert.Equal(1, await Database.ScalarAsync<int>(api.ConnectionString,
            "SELECT COUNT(*) FROM Users WHERE Email = @e", ("@e", email)));
    }

    [Fact]
    public async Task ID_10_a_stand_in_sign_in_with_the_address_of_an_existing_account_joins_it_only_after_the_owner_proves_it()
    {
        var name = Unique("owner");
        var email = $"{name}@example.test";
        var existing = await keycloak.CreateUserAsync(KeycloakFixture.Realm, name, email, firstName: "Olive", lastName: "Owner");
        await keycloak.CreateUserAsync(KeycloakFixture.SecondRealm, name, email, firstName: "Olive", lastName: "Owner");
        var people = new[]
        {
            (KeycloakFixture.SecondRealm, name, KeycloakFixture.PasswordOf(KeycloakFixture.SecondRealm, name)),
            (KeycloakFixture.Realm, name, KeycloakFixture.PasswordOf(KeycloakFixture.Realm, name)),
        };
        using var browser = new KeycloakBrowser(keycloak);

        // The sign-in stops at the page that says an email was sent: nothing is linked yet.
        var outcome = await browser.AuthorizeAsync(KeycloakFixture.Realm, Answers(people), idpHint: KeycloakFixture.BrokerAlias);

        Assert.Null(outcome.Code);
        Assert.Contains("email", outcome.Problem, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(KeycloakFixture.BrokerAlias, await keycloak.FederatedIdentitiesAsync(existing));

        var link = Regex.Match(await keycloak.NewMailTextAsync(email, 0, Token), @"https?://\S+").Value;
        var finished = await browser.ContinueAsync(new Uri(link), outcome.Verifier, Answers(people));

        Assert.True(finished.Code is not null, finished.Describe());
        var tokens = await browser.ExchangeAsync(KeycloakFixture.Realm, finished);
        // The same account of the realm, now with the stand-in as a way to sign in.
        Assert.Equal(existing, new JsonWebToken(tokens.Access).Subject);
        Assert.Contains(KeycloakFixture.BrokerAlias, await keycloak.FederatedIdentitiesAsync(existing));
    }


    // ---- account pre-hijacking ----
    //
    // The address is the victim's. The attacker registers it in the realm hms with a password of their own, which is
    // never verified by mail (the mail goes to the victim). Later the victim signs in through the stand-in provider with
    // the same, verified address and proves ownership with the emailed link. Expected behaviour: the attacker's password
    // must not open the account afterwards.

    private sealed record Hijack(string Name, string Email, string AttackerUser, string AttackerPassword, string Report);

    /// <summary>The attacker registers and the victim signs in and follows every emailed link, then stops or goes on.</summary>
    private async Task<Hijack> PrepareAsync(bool victimSetsNewPassword)
    {
        var name = Unique("victim");
        var email = $"{name}@example.test";
        await keycloak.CreateUserAsync(KeycloakFixture.SecondRealm, name, email, firstName: "Vic", lastName: "Victim");
        var attackerPassword = "Aa1!" + Guid.NewGuid().ToString("N")[..10];
        var attackerUser = "eve-" + name;

        KeycloakBrowser.Outcome registered;
        using (var attacker = new KeycloakBrowser(keycloak))
        {
            // Two pages: who they say they are, then a password of their own.
            registered = await attacker.AuthorizeAsync(KeycloakFixture.Realm, step =>
                step.Fields.ContainsKey("password-confirm")
                    ? new Dictionary<string, string>
                    {
                        ["password"] = attackerPassword, ["password-confirm"] = attackerPassword,
                    }
                    : step.Fields.ContainsKey("firstName")
                        ? new Dictionary<string, string>
                        {
                            ["firstName"] = "Eve", ["lastName"] = "Attacker", ["email"] = email,
                            ["username"] = attackerUser,
                        }
                        : null, registration: true);
            // Keycloak asks the attacker to verify the address; they cannot, the mail goes to the victim.
            Assert.True(registered.Code is null, "attacker got a code: " + registered.Describe());
        }

        // The attack is real: the attacker's account exists with that address, unverified.
        var attackerId = await keycloak.UserIdAsync(KeycloakFixture.Realm, attackerUser)
            .ContinueWith(t => t.IsCompletedSuccessfully ? t.Result : "", TaskScheduler.Default);
        Assert.True(attackerId != "", "The attacker's registration did not create the account: " + registered.Describe());

        var newPassword = "Nn1!" + Guid.NewGuid().ToString("N")[..10];
        var victimPeople = new[]
        {
            (KeycloakFixture.SecondRealm, name, KeycloakFixture.PasswordOf(KeycloakFixture.SecondRealm, name)),
        };
        Func<KeycloakBrowser.Step, Dictionary<string, string>?> answers = step =>
            victimSetsNewPassword && step.Fields.ContainsKey("password-new")
                ? new Dictionary<string, string> { ["password-new"] = newPassword, ["password-confirm"] = newPassword }
                : Answers(victimPeople)(step);

        var seen = await keycloak.MailCountAsync(email, Token);
        using var victim = new KeycloakBrowser(keycloak);
        var outcome = await victim.AuthorizeAsync(KeycloakFixture.Realm, answers, idpHint: KeycloakFixture.BrokerAlias);
        // Keycloak asks the victim to prove the account with the emailed link, and may ask again to verify the
        // address; the victim follows every link that was sent to them.
        for (var round = 0; round < 3 && outcome.Code is null && !(outcome.Problem ?? "").Contains("Update password"); round++)
        {
            string mail;
            try
            {
                mail = await keycloak.NewMailTextAsync(email, seen, Token);
            }
            catch (OperationCanceledException) when (!Token.IsCancellationRequested)
            {
                throw new Xunit.Sdk.XunitException("No mail came for the victim. " + outcome.Describe());
            }

            seen = await keycloak.MailCountAsync(email, Token);
            outcome = await victim.ContinueAsync(new Uri(Regex.Match(mail, @"https?://\S+").Value), outcome.Verifier, answers);
        }

        if (victimSetsNewPassword)
            Assert.True(outcome.Code is not null, "The victim could not sign in: " + outcome.Describe());
        else
            Assert.True((outcome.Problem ?? "").Contains("Update password"), "The victim did not reach the password page: " + outcome.Describe());
        return new Hijack(name, email, attackerUser, attackerPassword, outcome.Describe());
    }

    private async Task<KeycloakBrowser.Outcome> AttackerSignsInAsync(Hijack hijack)
    {
        using var attacker = new KeycloakBrowser(keycloak);
        var tried = false;
        return await attacker.AuthorizeAsync(KeycloakFixture.Realm, step =>
        {
            // One try; a refused password shows the same page again, which ends the attempt.
            if (tried || !step.Fields.ContainsKey("password"))
                return null;
            tried = true;
            return new Dictionary<string, string> { ["username"] = hijack.AttackerUser, ["password"] = hijack.AttackerPassword };
        });
    }

    [Fact]
    public async Task ID_10_the_password_of_an_attacker_who_registered_the_address_first_does_not_open_the_account_once_the_owner_has_linked_it()
    {
        var hijack = await PrepareAsync(victimSetsNewPassword: true);

        var attempt = await AttackerSignsInAsync(hijack);

        // Neither a code nor any page after the password: the password is simply wrong now.
        Assert.True(attempt.Code is null && (attempt.Problem ?? "").Contains("Invalid username or password"),
            "The attacker's password still opens the account of the victim. " + attempt.Describe());
    }

    [Fact]
    public async Task ID_10_the_password_of_the_attacker_does_not_open_the_account_while_the_owner_has_proved_it_but_not_yet_replaced_the_password()
    {
        // The victim has followed the emailed link and then leaves at the page that asks for a new password.
        var hijack = await PrepareAsync(victimSetsNewPassword: false);

        var attempt = await AttackerSignsInAsync(hijack);

        Assert.True(attempt.Code is null && (attempt.Problem ?? "").Contains("Invalid username or password"),
            "The attacker's password still opens the account the victim has linked. The attacker got to: "
            + attempt.Describe() + " | The victim stopped at: " + hijack.Report);
    }
}
