using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HotelManagementSystem.UnitTests.Platform;

/// <summary>The real API with a database address where nothing listens.</summary>
internal static class ApiHost
{
    public const string UnreachableDatabase =
        "Server=127.0.0.1,1;Database=none;User ID=none;Password=none;Connect Timeout=1;ConnectRetryCount=0;Encrypt=False";

    public const string Origin = "http://guest.example.test:5103";

    /// <summary>The address the images are said to be served from.</summary>
    public const string ImageBase = "http://api.example.test:5101";

    /// <summary>An empty images folder of this test run; hosts that need files are given their own.</summary>
    public static readonly string ImageRoot = Path.Combine(Path.GetTempPath(), "hms-unit-images-" + Guid.NewGuid().ToString("N"));

    public static WebApplicationFactory<Api.Program> Create(string environment = "Production",
        params (string Key, string Value)[] overrides)
    {
        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings:DBCS"] = UnreachableDatabase,
            ["WasmUrl"] = Origin,
            ["Cors:GuestOrigins"] = Origin,
            ["Email:Host"] = "",
            ["Images:Root"] = ImageRoot,
            ["Images:PublicBaseUrl"] = ImageBase,
        };
        // A test that configures its own providers gets exactly those.
        const string Providers = "Authentication:Providers:";
        if (!overrides.Any(o => o.Key.StartsWith(Providers, StringComparison.Ordinal)
            && !o.Key.StartsWith(Providers + "test:", StringComparison.Ordinal)))
        {
            foreach (var (key, value) in ProviderSettings())
                settings[key] = value;
        }

        foreach (var (key, value) in overrides)
            settings[key] = value;

        return Build(environment, settings);
    }

    public const string Authority = "https://sign-in.example.test/realm";

    /// <summary>One provider, keyed "test", that nothing contacts until a token or a sign-in asks for it.</summary>
    public static IEnumerable<(string Key, string Value)> ProviderSettings()
    {
        const string Prefix = "Authentication:Providers:test:";
        yield return (Prefix + "DisplayName", "Test");
        yield return (Prefix + "Authority", Authority);
        yield return (Prefix + "Audience", "hms-api");
        yield return (Prefix + "GuestClientId", "hms-guest");
        yield return (Prefix + "AdminClientId", "hms-admin");
        yield return (Prefix + "RoleClaim", "roles");
    }

    public static WebApplicationFactory<Api.Program> WithoutProviders() => Build("Production", new()
    {
        ["ConnectionStrings:DBCS"] = UnreachableDatabase,
        ["WasmUrl"] = Origin,
        ["Cors:GuestOrigins"] = Origin,
        ["Images:Root"] = ImageRoot,
        ["Images:PublicBaseUrl"] = ImageBase,
    });

    private static WebApplicationFactory<Api.Program> Build(string environment, Dictionary<string, string> settings)
    {

        return new WebApplicationFactory<Api.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            foreach (var (key, value) in settings)
                builder.UseSetting(key, value);
        });
    }
}
