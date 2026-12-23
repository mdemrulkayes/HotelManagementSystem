using HotelManagementSystem.IntegrationTests.Infrastructure;

namespace HotelManagementSystem.IntegrationTests;

/// <summary>A missing setting stops the real process, which names it and prints no secret.</summary>
public sealed class StartupTests
{
    private const string Secret = "integration-secret-value-that-must-not-be-printed-0123456789";

    private static readonly (string Key, string Value)[] Complete =
    [
        ("ConnectionStrings:DBCS", "Server=127.0.0.1,1;Database=none;User ID=none;Password=db-" + Secret),
        ("AppSettings:SecretKey", Secret),
        ("AppSettings:ValidIssuer", "issuer"),
        ("AppSettings:ValidAudience", "audience"),
        ("WasmUrl", "http://localhost:5103"),
        ("Cors:GuestOrigins", "http://localhost:5103"),
    ];

    [Theory]
    [InlineData("ConnectionStrings:DBCS")]
    [InlineData("AppSettings:SecretKey")]
    [InlineData("AppSettings:ValidIssuer")]
    [InlineData("AppSettings:ValidAudience")]
    [InlineData("WasmUrl")]
    [InlineData("Cors:GuestOrigins")]
    public async Task M2_10_the_api_does_not_start_without_a_required_setting(string missing)
    {
        var run = await ApiProcess.RunAsync([], Complete.Where(s => s.Key != missing).ToArray());

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains($"'{missing}'", run.Output);
        Assert.DoesNotContain(Secret, run.Output);
    }

    [Fact]
    public async Task Setup_without_a_connection_string_fails_and_names_it()
    {
        var run = await ApiProcess.RunAsync(["--setup"], []);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("ConnectionStrings:DBCS", run.Output);
    }
}
