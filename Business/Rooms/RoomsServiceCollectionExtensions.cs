using Business.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Business.Rooms;

public static class RoomsServiceCollectionExtensions
{
    /// <summary>The host also calls <c>AddImages</c> and registers <c>TimeProvider</c> and the context factory.</summary>
    public static IServiceCollection AddRooms(this IServiceCollection services) => services
        .AddShared()
        .AddScoped<SearchRooms>()
        .AddScoped<GetRoom>()
        .AddScoped<IRoomAdminService, RoomAdminService>();
}
