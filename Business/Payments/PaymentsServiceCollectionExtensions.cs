using Business.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Business.Payments;

public static class PaymentsServiceCollectionExtensions
{
    /// <summary>
    /// The use cases of payment verification. The host also registers <see cref="IPaymentGateway"/> (one
    /// implementation, always the real provider), <c>TimeProvider</c> and the context factory.
    /// </summary>
    public static IServiceCollection AddPayments(this IServiceCollection services) => services
        .AddShared()
        .AddScoped<ProcessSession>()
        .AddScoped<ReleaseHold>()
        .AddScoped<CheckPayment>()
        .AddScoped<AbandonCheckout>()
        .AddScoped<SettleHold>()
        .AddScoped<ProcessRefund>()
        .AddScoped<RefundNotice>();
}
