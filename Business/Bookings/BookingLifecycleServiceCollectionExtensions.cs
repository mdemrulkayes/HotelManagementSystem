using Business.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Business.Bookings;

public static class BookingLifecycleServiceCollectionExtensions
{
    /// <summary>
    /// The lifecycle use cases of slice 5 and <see cref="IBookingAdminService"/>. The host also registers
    /// <c>TimeProvider</c>, the context factory and <c>IImageStore</c> (<c>AddHmsImages</c>). Both hosts call it.
    /// </summary>
    public static IServiceCollection AddBookingLifecycle(this IServiceCollection services) => services
        .AddShared()
        .AddScoped<ListMyBookings>()
        .AddScoped<GetMyBooking>()
        .AddScoped<CancelBooking>()
        .AddScoped<CheckInBooking>()
        .AddScoped<CheckOutBooking>()
        .AddScoped<RetryRefund>()
        .AddScoped<IBookingAdminService, BookingAdminService>();
}
