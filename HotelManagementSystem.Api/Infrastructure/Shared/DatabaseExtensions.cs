#nullable enable
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HotelManagementSystem.Hosting;

internal sealed class ConnectionStringOptions
{
    public const string Section = "ConnectionStrings";

    public string DBCS { get; set; } = "";
}

internal static class DatabaseExtensions
{
    /// <summary>
    /// Registers <c>IDbContextFactory&lt;CoreDbContext&gt;</c> and, for the existing repositories and Identity,
    /// a scoped <c>CoreDbContext</c>. No retry strategy: it conflicts with explicit transactions.
    /// </summary>
    public static IServiceCollection AddHmsDatabase(this IServiceCollection services)
    {
        services.AddOptions<ConnectionStringOptions>()
            .BindConfiguration(ConnectionStringOptions.Section)
            .Validate(o => !string.IsNullOrWhiteSpace(o.DBCS), "Setting 'ConnectionStrings:DBCS' is required.")
            .ValidateOnStart();

        services.AddDbContextFactory<CoreDbContext>(
            (provider, options) => options.UseSqlServer(
                provider.GetRequiredService<IConfiguration>().GetConnectionString("DBCS")),
            ServiceLifetime.Scoped);

        return services;
    }
}
