using System.Threading;
using System.Threading.Tasks;

namespace Business.Bookings;

/// <summary>
/// Reads a checkout session from the payment provider. Temporary: slice 4 replaces it with <c>IPaymentGateway</c>.
/// </summary>
public interface ICheckoutSessionReader
{
    /// <summary>
    /// Null when the provider has no such session. An unreachable or unconfigured provider is
    /// <c>payment_unavailable</c>.
    /// </summary>
    Task<CheckoutSessionState?> GetAsync(string sessionId, CancellationToken ct);
}
