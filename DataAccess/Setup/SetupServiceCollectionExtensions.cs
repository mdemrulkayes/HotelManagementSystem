using Microsoft.Extensions.DependencyInjection;

namespace DataAccess.Setup;

public static class SetupServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="ISetupRunner"/> and the upgrade steps. The host has already registered configuration,
    /// logging, TimeProvider and <c>IDbContextFactory&lt;CoreDbContext&gt;</c>.
    /// </summary>
    public static IServiceCollection AddDatabaseSetup(this IServiceCollection services)
    {
        // Upgrade steps of later slices go here, in the order of architecture 3.3:
        // services.AddScoped<IUpgradeStep, ...>();
        services.AddScoped<IUpgradeStep, IdentityUpgradeStep>();
        services.AddScoped<IUpgradeStep, CatalogueUpgradeStep>();
        services.AddScoped<IUpgradeStep, BookingsUpgradeStep>();
        services.AddScoped<IUpgradeStep, DemoSeedStep>();
        services.AddScoped<IUpgradeStep, DemoReviewsStep>();
        return services.AddScoped<ISetupRunner, SetupRunner>();
    }
}
