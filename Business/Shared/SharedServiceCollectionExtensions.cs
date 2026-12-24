using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Business.Shared;

public static class SharedServiceCollectionExtensions
{
    /// <summary>
    /// The host registers <c>TimeProvider</c> and the context factory. Features call this themselves, so a host cannot
    /// forget it; registering twice is harmless.
    /// </summary>
    public static IServiceCollection AddShared(this IServiceCollection services)
    {
        services.TryAddSingleton<HotelClock>();
        services.TryAddScoped<RoomLock>();
        return services;
    }
}
