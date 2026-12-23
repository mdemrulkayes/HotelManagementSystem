using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HotelManagementSystem.UnitTests.Platform;

/// <summary>The real API with a database address where nothing listens.</summary>
internal static class ApiHost
{
    public const string UnreachableDatabase =
        "Server=127.0.0.1,1;Database=none;User ID=none;Password=none;Connect Timeout=1;ConnectRetryCount=0;Encrypt=False";

    public const string Origin = "http://guest.example.test:5103";

    public static WebApplicationFactory<Api.Program> Create(string environment = "Production",
        params (string Key, string Value)[] overrides)
    {
        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings:DBCS"] = UnreachableDatabase,
            ["AppSettings:SecretKey"] = new string('k', 64),
            ["AppSettings:ValidIssuer"] = "issuer",
            ["AppSettings:ValidAudience"] = "audience",
            ["WasmUrl"] = Origin,
            ["Cors:GuestOrigins"] = Origin,
            ["Email:Host"] = "",
        };
        foreach (var (key, value) in overrides)
            settings[key] = value;

        return new WebApplicationFactory<Api.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            foreach (var (key, value) in settings)
                builder.UseSetting(key, value);
        });
    }
}
