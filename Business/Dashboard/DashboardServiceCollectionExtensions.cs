using Business.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Business.Dashboard;

public static class DashboardServiceCollectionExtensions
{
    /// <summary>The host also registers <c>TimeProvider</c>, <c>IConfiguration</c> and the context factory.</summary>
    public static IServiceCollection AddDashboard(this IServiceCollection services) => services
        .AddShared()
        .AddScoped<IDashboardService, DashboardService>();
}
