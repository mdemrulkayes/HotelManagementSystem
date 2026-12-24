using Business.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Business.Bookings;

public static class BookingsServiceCollectionExtensions
{
    /// <summary>
    /// The host also registers <c>TimeProvider</c> and the context factory, and <see cref="Business.Payments.IPaymentGateway"/>.
    /// Without a gateway the app still starts and checkout answers <c>payment_unavailable</c>.
    /// </summary>
    public static IServiceCollection AddBookings(this IServiceCollection services) => services
        .AddShared()
        .AddScoped<GetQuote>()
        .AddScoped<CheckoutSession>()
        .AddScoped<CreateBooking>()
        .AddScoped<GetBooking>()
        // The old checkout, until the guest pages change (slice 4, task 4.4).
        .AddScoped<CreateOrder>()
        .AddScoped<VerifyOrderPayment>();
}
