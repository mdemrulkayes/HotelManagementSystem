using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.UnitTests.Platform;

public sealed class ApiHostingTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_database_the_app_is_live_but_not_ready()
    {
        await using var host = ApiHost.Create();
        using var client = host.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await client.GetAsync("/health/ready", Token)).StatusCode);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task An_unhandled_failure_gives_a_reference_and_no_exception_text(string environment)
    {
        await using var host = ApiHost.Create(environment);
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add("Origin", ApiHost.Origin);

        var response = await client.GetAsync("/api/hotelrooms", Token);
        var body = await response.Content.ReadAsStringAsync(Token);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(body);
        var reference = json.RootElement.GetProperty("referenceId").GetString()!;
        Assert.Equal("server_error", json.RootElement.GetProperty("code").GetString());
        Assert.Equal(reference, Assert.Single(response.Headers.GetValues("X-Reference-Id")));
        Assert.Contains(reference, json.RootElement.GetProperty("errorMessage").GetString());
        Assert.DoesNotContain("Exception", body);
        Assert.DoesNotContain("SqlClient", body);
        // The guest site must be able to read the reference of a failure.
        Assert.Equal(ApiHost.Origin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
    }

    [Theory]
    [InlineData(ApiHost.Origin, true)]
    [InlineData("http://elsewhere.example.test", false)]
    public async Task Cors_allows_only_the_configured_guest_origins(string origin, bool allowed)
    {
        await using var host = ApiHost.Create();
        using var client = host.CreateClient();
        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/hotelrooms");
        preflight.Headers.Add("Origin", origin);
        preflight.Headers.Add("Access-Control-Request-Method", "GET");

        var response = await client.SendAsync(preflight, Token);

        Assert.Equal(allowed, response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task A_missing_token_is_a_problem_with_a_reference()
    {
        await using var host = ApiHost.Create();
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        var response = await client.GetAsync("/api/hotelrooms/1", Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        Assert.Equal("unauthenticated", json.RootElement.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("Development", "false", HttpStatusCode.OK)]
    [InlineData("Production", "false", HttpStatusCode.NotFound)]
    [InlineData("Production", "true", HttpStatusCode.OK)]
    public async Task The_OpenApi_document_needs_Development_or_the_switch(string environment, string enabled,
        HttpStatusCode expected)
    {
        await using var host = ApiHost.Create(environment, ("OpenApi:Enabled", enabled));
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        Assert.Equal(expected, (await client.GetAsync("/openapi/v1.json", Token)).StatusCode);
    }

    [Theory]
    [InlineData("ConnectionStrings:DBCS", "", "ConnectionStrings:DBCS")]
    [InlineData("AppSettings:SecretKey", "too-short-value", "AppSettings:SecretKey")]
    [InlineData("Cors:GuestOrigins", "", "Cors:GuestOrigins")]
    [InlineData("Cors:GuestOrigins", "*", "Cors:GuestOrigins")]
    [InlineData("WasmUrl", "", "WasmUrl")]
    public async Task A_bad_setting_stops_startup_and_is_named_without_its_value(string key, string value,
        string named)
    {
        await using var host = ApiHost.Create(overrides: (key, value));

        var failure = Assert.ThrowsAny<OptionsValidationException>(() => host.CreateClient());

        Assert.Contains(named, failure.Message);
        if (value.Length > 1)
            Assert.DoesNotContain(value, failure.Message);
    }

    [Fact]
    public async Task Unencrypted_mail_is_refused_outside_Development()
    {
        await using var host = ApiHost.Create("Production",
            ("Email:Host", "mail"), ("Email:Security", "None"), ("Email:FromAddress", "a@example.test"));

        var failure = Assert.ThrowsAny<OptionsValidationException>(() => host.CreateClient());

        Assert.Contains("Email:Security", failure.Message);
    }
}
