using Microsoft.Extensions.DependencyInjection;

namespace Business.Bookings;

public static class BookingsServiceCollectionExtensions
{
    /// <summary>The host also registers the context factory and <see cref="ICheckoutSessionReader"/>.</summary>
    public static IServiceCollection AddBookings(this IServiceCollection services) => services
        .AddScoped<CreateOrder>()
        .AddScoped<VerifyOrderPayment>();
}
