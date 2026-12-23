using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Business.Accounts;
using HotelManagementSystem.UnitTests.Platform;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.UnitTests.Auth;

public sealed class ApiAuthenticationTests : IAsyncLifetime
{
    private static readonly TestProvider First = new("first");
    private static readonly TestProvider Second = new("second");

    private readonly FakeAccounts _accounts = new();
    private WebApplicationFactory<Api.Program> _host = default!;
    private HttpClient _client = default!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        var settings = First.Settings().Concat(Second.Settings()).Select(s => (s.Key, s.Value)).ToArray();
        _host = ApiHost.Create("Production", settings).WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services =>
            {
                services.AddSingleton<IAccountService>(_accounts);
                foreach (var provider in new[] { First, Second })
                {
                    services.PostConfigure<JwtBearerOptions>("provider-" + provider.Key,
                        options => options.ConfigurationManager = provider.Manager);
                }
            }));
        _client = _host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _host.DisposeAsync();
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? token,
        object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await _client.SendAsync(request, Token);
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        return json.RootElement.GetProperty("code").GetString();
    }

    [Fact]
    public async Task A_valid_token_of_either_provider_reaches_the_account_of_that_provider()
    {
        foreach (var provider in new[] { First, Second })
        {
            var response = await SendAsync(HttpMethod.Get, "/api/me", provider.Token());

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains($"\"providerKey\":\"{provider.Key}\"", await response.Content.ReadAsStringAsync(Token));
        }

        Assert.Equal(["first/user", "second/user"], _accounts.Resolved);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("not-a-token")]
    [InlineData("altered")]
    [InlineData("expired")]
    [InlineData("other-audience")]
    [InlineData("id-token")]
    [InlineData("unknown-issuer")]
    [InlineData("other-providers-key")]
    [InlineData("no-account")]
    public async Task Every_other_token_is_refused(string kind)
    {
        var token = kind switch
        {
            "none" => null,
            "not-a-token" => "abc.def",
            "altered" => First.Token()[..^8] + "AAAAAAAA",
            "expired" => First.Token(lifetime: TimeSpan.FromMinutes(-2)),
            "other-audience" => First.Token(audience: "another-api"),
            "id-token" => First.Token(audience: "hms-guest"),
            "unknown-issuer" => First.Token(issuer: "https://elsewhere.example.test"),
            "other-providers-key" => First.Token(signingKey: Second.SigningKey),
            _ => First.Token(kind),
        };

        var response = await SendAsync(HttpMethod.Get, "/api/me", token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("unauthenticated", await CodeAsync(response));
        Assert.Contains(response.Headers.WwwAuthenticate, h => h.Scheme == "Bearer");
    }

    [Fact]
    public async Task A_failure_while_reading_the_account_is_a_server_error_without_detail()
    {
        var response = await SendAsync(HttpMethod.Get, "/api/me", First.Token("database-down"));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("secret database detail", await response.Content.ReadAsStringAsync(Token));
    }

    [Theory]
    [InlineData("unverified", "account_not_linked")]
    [InlineData("admin", "forbidden")]
    public async Task Guest_endpoints_say_why_they_refuse(string subject, string code)
    {
        var response = await SendAsync(HttpMethod.Post, "/api/roomorder", First.Token(subject), new { });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(code, await CodeAsync(response));
    }

    [Fact]
    public async Task A_linked_guest_passes_the_Guest_policy()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/roomorder", First.Token(), new { });

        // Past authorization: the empty order is refused by validation.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("POST", "/api/account/signin")]
    [InlineData("POST", "/api/account/signup")]
    [InlineData("GET", "/nothing/here.json")]
    public async Task Addresses_without_an_endpoint_are_not_found(string method, string path)
    {
        var response = await SendAsync(new HttpMethod(method), path, null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("not_found", await CodeAsync(response));
    }

    [Fact]
    public async Task Endpoints_stay_closed_to_anonymous_callers_and_public_ones_stay_open()
    {
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await SendAsync(HttpMethod.Get, "/api/hotelrooms/1", null)).StatusCode);
        // A wrong method on a real route is still behind the fallback policy.
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Delete, "/api/me", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, "/api/config", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, "/health/live", null)).StatusCode);
    }

    [Fact]
    public async Task Field_errors_and_the_booking_reach_the_caller()
    {
        var response = await SendAsync(HttpMethod.Put, "/api/me/phone", First.Token(), new { phone = "x" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        Assert.Equal("Bad number.", json.RootElement.GetProperty("errors").GetProperty("phone")[0].GetString());
        Assert.Equal(7, json.RootElement.GetProperty("bookingId").GetInt32());
    }

    [Fact]
    public async Task With_the_provider_unreachable_tokens_are_refused_and_public_endpoints_work()
    {
        await using var host = ApiHost.Create("Development",
            ("Authentication:Providers:test:Authority", "http://127.0.0.1:1/realm"));
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            First.Token(issuer: "http://127.0.0.1:1/realm"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/config", Token)).StatusCode);
    }

    [Fact]
    public async Task The_OpenApi_document_offers_sign_in_at_the_provider()
    {
        await using var host = ApiHost.Create("Development");
        using var client = host.CreateClient();

        var document = await client.GetStringAsync("/openapi/v1.json", Token);

        Assert.Contains("\"openIdConnect\"", document);
        Assert.Contains(ApiHost.Authority + "/.well-known/openid-configuration", document);
    }

    [Theory]
    [InlineData("DisplayName", "")]
    [InlineData("Audience", "")]
    [InlineData("GuestClientId", "")]
    [InlineData("AdminClientId", "")]
    [InlineData("RoleClaim", "")]
    [InlineData("Authority", "http://plain.example.test")]
    [InlineData("MetadataAddress", "http://plain.example.test/metadata")]
    public async Task A_bad_provider_setting_stops_startup_and_is_named(string setting, string value)
    {
        await using var host = ApiHost.Create("Production", ($"Authentication:Providers:test:{setting}", value));

        var failure = Assert.ThrowsAny<OptionsValidationException>(() => host.CreateClient());

        Assert.Contains($"Authentication:Providers:test:{setting}", failure.Message);
        Assert.DoesNotContain("plain.example.test", failure.Message);
    }

    [Fact]
    public async Task An_empty_provider_list_stops_startup()
    {
        await using var host = ApiHost.WithoutProviders();

        var failure = Assert.ThrowsAny<OptionsValidationException>(() => host.CreateClient());

        Assert.Contains("Authentication:Providers", failure.Message);
    }

    [Fact]
    public async Task Two_providers_cannot_share_an_issuer()
    {
        var copy = First.Settings()
            .Select(s => (s.Key.Replace(":first:", ":copy:"), s.Value))
            .Concat(First.Settings().Select(s => (s.Key, s.Value))).ToArray();
        await using var host = ApiHost.Create("Production", copy);

        var failure = Assert.ThrowsAny<OptionsValidationException>(() => host.CreateClient());

        Assert.Contains("Authority", failure.Message);
    }
}
