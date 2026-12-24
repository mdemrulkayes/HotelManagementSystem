using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HotelManagementSystem.UnitTests.Platform;

/// <summary>The real admin site with one provider and a database address where nothing listens.</summary>
internal static class AdminHost
{
    public static WebApplicationFactory<BlazorServer.Program> Create(params (string Key, string Value)[] overrides)
    {
        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings:DBCS"] = ApiHost.UnreachableDatabase,
            ["Images:Root"] = ApiHost.ImageRoot,
            ["Images:PublicBaseUrl"] = ApiHost.ImageBase,
        };
        foreach (var (key, value) in ApiHost.ProviderSettings())
            settings[key] = value;
        settings["Authentication:Providers:test:AdminClientSecret"] = "test-secret";
        foreach (var (key, value) in overrides)
            settings[key] = value;

        return new WebApplicationFactory<BlazorServer.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            foreach (var (key, value) in settings)
                builder.UseSetting(key, value);
        });
    }
}
