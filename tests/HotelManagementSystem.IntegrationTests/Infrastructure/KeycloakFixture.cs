using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using Testcontainers.Keycloak;

[assembly: AssemblyFixture(typeof(HotelManagementSystem.IntegrationTests.Infrastructure.KeycloakFixture))]

namespace HotelManagementSystem.IntegrationTests.Infrastructure;

/// <summary>
/// One throwaway Keycloak 26.8 and one throwaway Mailpit for the whole run, on random ports and a network of their
/// own. Two realms are made from <c>infra/keycloak/hms-realm.json</c>: <c>hms</c>, and <c>second</c> as a second
/// provider and as the stand-in for Google. Starting overlaps with the SQL Server container; the first test that
/// needs it waits for it.
/// </summary>
public sealed class KeycloakFixture : IAsyncLifetime
{
    public const string Image = "quay.io/keycloak/keycloak:26.8.4";
    public const string Realm = "hms";
    public const string SecondRealm = "second";
    public const string BrokerAlias = "second";

    private static readonly string AdminPassword = "Adm!" + Guid.NewGuid().ToString("N");
    private static readonly string BrokerSecret = "Brk-" + Guid.NewGuid().ToString("N");

    // Test passwords are made up per run and kept only in memory.
    private static readonly ConcurrentDictionary<string, string> Passwords = new();

    private readonly INetwork _network = new NetworkBuilder().Build();
    private readonly IContainer _mail;
    private readonly KeycloakContainer _keycloak;
    private readonly HttpClient _http = new();
    private Task? _start;
    private string? _adminToken;
    private DateTime _adminTokenExpires;

    public KeycloakFixture()
    {
        _mail = new ContainerBuilder("axllent/mailpit:v1.35.1")
            .WithNetwork(_network)
            .WithNetworkAliases("mail")
            .WithPortBinding(8025, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8025).ForPath("/livez")))
            .Build();
        _keycloak = new KeycloakBuilder(Image)
            .WithNetwork(_network)
            .WithUsername("admin")
            .WithPassword(AdminPassword)
            .Build();
    }

    /// <summary>The address of Keycloak as the test machine sees it. The issuer of every token starts with it.</summary>
    public string BaseAddress { get; private set; } = "";

    public string Authority(string realm = Realm) => $"{BaseAddress}/realms/{realm}";

    public static string PasswordOf(string realm, string username) =>
        Passwords.GetOrAdd($"{realm}/{username}", _ => "Pw!a1" + Guid.NewGuid().ToString("N")[..12]);

    public ValueTask InitializeAsync()
    {
        _start = StartAsync();
        return ValueTask.CompletedTask;
    }

    /// <summary>Waits until both realms exist. A failure to start is reported here, by the tests that need Keycloak.</summary>
    public Task ReadyAsync() => _start ?? throw new InvalidOperationException("The fixture was not started.");

    public async ValueTask DisposeAsync()
    {
        if (_start is not null)
            await _start.ContinueWith(_ => { }, TaskScheduler.Default);
        _http.Dispose();
        await _keycloak.DisposeAsync();
        await _mail.DisposeAsync();
        await _network.DisposeAsync();
    }

    private async Task StartAsync()
    {
        await _network.CreateAsync();
        await Task.WhenAll(_mail.StartAsync(), _keycloak.StartAsync());
        // 127.0.0.1, not localhost: tokens then name http://127.0.0.1:port/realms/..., which is what the API is given.
        BaseAddress = _keycloak.GetBaseAddress().TrimEnd('/')
            .Replace("localhost", "127.0.0.1", StringComparison.OrdinalIgnoreCase);

        await CreateRealmAsync(Realm);
        await CreateRealmAsync(SecondRealm);
        await CreateBrokerAsync();
    }

    // ---- realms ----

    /// <summary>The realm of the repository, renamed, with a mail server, test passwords and a client secret.</summary>
    private async Task CreateRealmAsync(string name)
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hms-realm.json");
        Assert.True(File.Exists(file), "The realm file infra/keycloak/hms-realm.json was not copied to the output.");
        var realm = JsonNode.Parse(await File.ReadAllTextAsync(file))!.AsObject();
        realm["realm"] = name;
        realm["displayName"] = name;
        // The container is reached from the Docker gateway address, which Keycloak does not count as local.
        realm["sslRequired"] = "none";
        realm["smtpServer"]!["host"] = "mail";
        realm["verifyEmail"] = true;
        realm["resetPasswordAllowed"] = true;
        foreach (var client in realm["clients"]!.AsArray().Select(c => c!.AsObject()))
        {
            if (client["publicClient"]?.GetValue<bool>() == false)
                client["secret"] = "Adm-" + Guid.NewGuid().ToString("N");
        }

        foreach (var user in realm["users"]!.AsArray().Select(u => u!.AsObject()))
        {
            user["credentials"] = new JsonArray(new JsonObject
            {
                ["type"] = "password", ["temporary"] = false,
                ["value"] = PasswordOf(name, user["username"]!.GetValue<string>()),
            });
        }

        using var response = await SendAsync(HttpMethod.Post, "/admin/realms", realm);
        await EnsureAsync(response, "create realm " + name);
    }

    /// <summary>Makes <c>second</c> an identity provider of <c>hms</c>, as Google is in the real realm.</summary>
    private async Task CreateBrokerAsync()
    {
        using (var client = await SendAsync(HttpMethod.Post, $"/admin/realms/{SecondRealm}/clients", new JsonObject
        {
            ["clientId"] = "hms-broker",
            ["enabled"] = true,
            ["publicClient"] = false,
            ["standardFlowEnabled"] = true,
            ["secret"] = BrokerSecret,
            ["redirectUris"] = new JsonArray("*"),
        }))
            await EnsureAsync(client, "create the broker client");

        // Keycloak reaches its other realm on port 8080 inside the container; the browser uses the mapped port.
        const string Inside = "http://localhost:8080/realms/" + SecondRealm + "/protocol/openid-connect";
        using var provider = await SendAsync(HttpMethod.Post, $"/admin/realms/{Realm}/identity-provider/instances",
            new JsonObject
            {
                ["alias"] = BrokerAlias,
                ["providerId"] = "oidc",
                ["displayName"] = "Second",
                ["enabled"] = true,
                // As the real realm file does for Google.
                ["trustEmail"] = true,
                ["firstBrokerLoginFlowAlias"] = "first broker login",
                ["config"] = new JsonObject
                {
                    ["authorizationUrl"] = $"{Authority(SecondRealm)}/protocol/openid-connect/auth",
                    ["tokenUrl"] = Inside + "/token",
                    ["jwksUrl"] = Inside + "/certs",
                    ["useJwksUrl"] = "true",
                    ["validateSignature"] = "true",
                    ["clientId"] = "hms-broker",
                    ["clientSecret"] = BrokerSecret,
                    ["clientAuthMethod"] = "client_secret_post",
                    ["defaultScope"] = "openid profile email",
                    ["syncMode"] = "IMPORT",
                },
            });
        await EnsureAsync(provider, "create the identity provider");
    }

    // ---- users ----

    /// <summary>Creates a person in a realm and returns their id (the <c>sub</c> of their tokens).</summary>
    public async Task<string> CreateUserAsync(string realm, string username, string email, bool emailVerified = true,
        string[]? roles = null, string? password = null, string firstName = "Test", string lastName = "Person")
    {
        await ReadyAsync();
        using var create = await SendAsync(HttpMethod.Post, $"/admin/realms/{realm}/users", new JsonObject
        {
            ["username"] = username,
            ["email"] = email,
            ["emailVerified"] = emailVerified,
            ["firstName"] = firstName,
            ["lastName"] = lastName,
            ["enabled"] = true,
            ["credentials"] = new JsonArray(new JsonObject
            {
                ["type"] = "password", ["temporary"] = false, ["value"] = password ?? PasswordOf(realm, username),
            }),
        });
        await EnsureAsync(create, "create user " + username);
        var id = await UserIdAsync(realm, username);
        foreach (var role in roles ?? [])
        {
            using var representation = await SendAsync(HttpMethod.Get, $"/admin/realms/{realm}/roles/{role}", null);
            var body = JsonNode.Parse(await representation.Content.ReadAsStringAsync())!;
            using var map = await SendAsync(HttpMethod.Post, $"/admin/realms/{realm}/users/{id}/role-mappings/realm",
                new JsonArray(body));
            await EnsureAsync(map, "give role " + role);
        }

        return id;
    }

    public async Task<string> UserIdAsync(string realm, string username)
    {
        using var response = await SendAsync(HttpMethod.Get,
            $"/admin/realms/{realm}/users?exact=true&username={Uri.EscapeDataString(username)}", null);
        await EnsureAsync(response, "find user " + username);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsArray().Single()!["id"]!
            .GetValue<string>();
    }

    public async Task SetEnabledAsync(string realm, string userId, bool enabled)
    {
        using var response = await SendAsync(HttpMethod.Put, $"/admin/realms/{realm}/users/{userId}",
            new JsonObject { ["enabled"] = enabled });
        await EnsureAsync(response, "change user");
    }

    /// <summary>The identity providers a person of <c>hms</c> is linked to.</summary>
    public async Task<string[]> FederatedIdentitiesAsync(string userId)
    {
        using var response = await SendAsync(HttpMethod.Get,
            $"/admin/realms/{Realm}/users/{userId}/federated-identity", null);
        await EnsureAsync(response, "read links");
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsArray()
            .Select(l => l!["identityProvider"]!.GetValue<string>()).ToArray();
    }

    // ---- mail ----

    private string MailAddress => $"http://{_mail.Hostname}:{_mail.GetMappedPublicPort(8025)}";

    /// <summary>How many mails an address has had so far.</summary>
    public async Task<int> MailCountAsync(string to, CancellationToken cancellationToken) =>
        JsonNode.Parse(await _http.GetStringAsync(
            $"{MailAddress}/api/v1/search?query={Uri.EscapeDataString("to:" + to)}", cancellationToken))!["messages_count"]!
            .GetValue<int>();

    /// <summary>
    /// The text of the newest mail to an address, once it has more than <paramref name="alreadySeen"/> mails. Waits for
    /// it up to a limit: the mail is sent while the page is answered.
    /// </summary>
    public async Task<string> NewMailTextAsync(string to, int alreadySeen, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        while (true)
        {
            var list = JsonNode.Parse(await _http.GetStringAsync(
                $"{MailAddress}/api/v1/search?query={Uri.EscapeDataString("to:" + to)}", limit.Token))!;
            if (list["messages_count"]!.GetValue<int>() > alreadySeen)
            {
                var message = JsonNode.Parse(await _http.GetStringAsync(
                    $"{MailAddress}/api/v1/message/{list["messages"]![0]!["ID"]!.GetValue<string>()}", limit.Token))!;
                return message["Text"]!.GetValue<string>();
            }

            await Task.Delay(250, limit.Token);
        }
    }
    // ---- admin API ----

    private async Task<string> AdminTokenAsync()
    {
        if (_adminToken is not null && DateTime.UtcNow < _adminTokenExpires)
            return _adminToken;

        using var response = await _http.PostAsync($"{BaseAddress}/realms/master/protocol/openid-connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "password", ["client_id"] = "admin-cli", ["username"] = "admin",
                ["password"] = AdminPassword,
            }));
        await EnsureAsync(response, "admin sign-in");
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        _adminTokenExpires = DateTime.UtcNow.AddSeconds(json["expires_in"]!.GetValue<int>() - 15);
        return _adminToken = json["access_token"]!.GetValue<string>();
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, JsonNode? body)
    {
        using var request = new HttpRequestMessage(method, BaseAddress + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await AdminTokenAsync());
        if (body is not null)
            request.Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        return await _http.SendAsync(request);
    }

    private static async Task EnsureAsync(HttpResponseMessage response, string what)
    {
        if (!response.IsSuccessStatusCode)
            Assert.Fail($"Keycloak could not {what}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }
}
