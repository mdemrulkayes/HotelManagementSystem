using HotelManagementSystem.IntegrationTests.Infrastructure;

namespace HotelManagementSystem.IntegrationTests;

/// <summary>A missing or unusable setting stops the real process, which names it and prints no secret.</summary>
public sealed class StartupTests
{
    private const string Secret = "integration-secret-value-that-must-not-be-printed-0123456789";
    private const string Provider = "Authentication:Providers:test:";

    private static readonly (string Key, string Value)[] Complete =
    [
        ("ConnectionStrings:DBCS", "Server=127.0.0.1,1;Database=none;User ID=none;Password=db-" + Secret),
        ("WasmUrl", "http://localhost:5103"),
        ("Cors:GuestOrigins", "http://localhost:5103"),
        (Provider + "DisplayName", "Test"),
        (Provider + "Authority", "https://sign-in.example.test/realm"),
        (Provider + "Audience", "hms-api"),
        (Provider + "GuestClientId", "hms-guest"),
        (Provider + "AdminClientId", "hms-admin"),
        (Provider + "RoleClaim", "roles"),
    ];

    private static (string Key, string Value)[] Without(string key) => Complete.Where(s => s.Key != key).ToArray();

    [Theory]
    [InlineData("ConnectionStrings:DBCS")]
    [InlineData("WasmUrl")]
    [InlineData("Cors:GuestOrigins")]
    [InlineData(Provider + "DisplayName")]
    [InlineData(Provider + "Authority")]
    [InlineData(Provider + "Audience")]
    [InlineData(Provider + "GuestClientId")]
    [InlineData(Provider + "AdminClientId")]
    [InlineData(Provider + "RoleClaim")]
    public async Task M2_10_the_api_does_not_start_without_a_required_setting(string missing)
    {
        var run = await ApiProcess.RunAsync([], Without(missing));

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains($"'{missing}'", run.Output);
        Assert.DoesNotContain(Secret, run.Output);
    }

    [Fact]
    public async Task M5_14_the_api_does_not_start_without_the_public_image_address()
    {
        var run = await ApiProcess.RunAsync([], Complete, "Images:PublicBaseUrl");

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains("'Images:PublicBaseUrl'", run.Output);
        Assert.DoesNotContain(Secret, run.Output);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("api.example.test")]
    [InlineData("/images")]
    [InlineData("ftp://api.example.test")]
    [InlineData("javascript:alert(1)")]
    public async Task M5_14_the_api_does_not_start_with_an_image_address_that_is_not_http(string value)
    {
        var run = await ApiProcess.RunAsync([], [.. Complete, ("Images:PublicBaseUrl", value)]);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains("'Images:PublicBaseUrl'", run.Output);
        // Names the setting, never the value.
        if (value.Trim().Length > 0)
            Assert.DoesNotContain(value, run.Output);
    }

    [Fact]
    public async Task M6_03_the_api_does_not_start_without_any_sign_in_provider()
    {
        var run = await ApiProcess.RunAsync([], Complete.Where(s => !s.Key.StartsWith(Provider)).ToArray());

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains("'Authentication:Providers'", run.Output);
        Assert.DoesNotContain(Secret, run.Output);
    }

    [Fact]
    public async Task ID_02_two_providers_with_one_authority_stop_startup()
    {
        var second = Complete.Where(s => s.Key.StartsWith(Provider))
            .Select(s => (s.Key.Replace(":test:", ":again:"), s.Value));

        var run = await ApiProcess.RunAsync([], [.. Complete, .. second]);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains("needs its own 'Authority'", run.Output);
    }

    [Fact]
    public async Task ID_03_a_plain_http_provider_address_stops_startup_outside_Development()
    {
        var run = await ApiProcess.RunAsync([], [.. Without(Provider + "Authority"),
            (Provider + "Authority", "http://sign-in.example.test/realm")]);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains($"'{Provider}Authority'", run.Output);
        Assert.Contains("https", run.Output);
    }

    [Fact]
    public async Task Setup_without_a_connection_string_fails_and_names_it()
    {
        var run = await ApiProcess.RunAsync(["--setup"], []);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("ConnectionStrings:DBCS", run.Output);
    }

    [Fact]
    public async Task Setup_needs_no_sign_in_provider()
    {
        // The database job of the containers has no provider settings. The database here is unreachable on purpose.
        var run = await ApiProcess.RunAsync(["--setup"],
            [("ConnectionStrings:DBCS", "Server=127.0.0.1,1;Database=none;User ID=none;Password=none;Connect Timeout=1")]);

        Assert.NotEqual(0, run.ExitCode);
        Assert.DoesNotContain("Authentication:Providers", run.Output);
    }
}
