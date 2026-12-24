using Business.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Business.Catalog;

public static class CatalogServiceCollectionExtensions
{
    /// <summary>The host also registers <c>TimeProvider</c> and the context factory.</summary>
    public static IServiceCollection AddCatalog(this IServiceCollection services) => services
        .AddShared()
        .AddScoped<GetSearchOptions>()
        .AddScoped<IHotelAdminService, HotelAdminService>()
        .AddScoped<ICatalogAdminService, CatalogAdminService>();
}
