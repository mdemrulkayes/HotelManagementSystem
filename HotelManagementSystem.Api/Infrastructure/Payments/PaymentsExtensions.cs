#nullable enable
using Business.Payments;
using HotelManagementSystem.Api.Workers;
using Microsoft.Extensions.DependencyInjection;

namespace HotelManagementSystem.Api.Infrastructure.Payments;

public static class PaymentsExtensions
{
    /// <summary>
    /// Registers the Stripe gateway (the only <see cref="IPaymentGateway"/>), the payment use cases and the hold and refund workers.
    /// Without <c>Stripe:ApiKey</c> the app starts and checkout answers <c>payment_unavailable</c>.
    /// </summary>
    public static IServiceCollection AddHmsPayments(this IServiceCollection services)
    {
        services.AddOptions<StripeOptions>().BindConfiguration(StripeOptions.Section);
        services.AddSingleton<IPaymentGateway, StripePaymentGateway>();
        services.AddPayments();
        services.AddHostedService<HoldWorker>();
        services.AddHostedService<RefundWorker>();
        return services;
    }
}
