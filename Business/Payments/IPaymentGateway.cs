using System.Threading;
using System.Threading.Tasks;

namespace Business.Payments;

/// <summary>
/// The only door from <c>Business</c> to the payment provider (architecture 2.2, 6.8). The one implementation in the
/// application talks to Stripe; <c>Business</c> never references it. Members do not throw for a provider failure:
/// every way a call can end is an outcome, because what happens next depends on which one it was (architecture 6.3).
/// They may throw only <see cref="System.OperationCanceledException"/> when the caller's token is cancelled.
/// </summary>
public interface IPaymentGateway
{
    /// <summary>
    /// Creates the hosted checkout session of a booking. A repeat with the same <see cref="CheckoutSessionRequest.IdempotencyKey"/>
    /// returns the same session, or <see cref="SessionCreationKind.KeyInUse"/> while the first call is still running.
    /// </summary>
    Task<SessionCreation> CreateSessionAsync(CheckoutSessionRequest request, CancellationToken ct);

    /// <summary>Reads a session from the provider. Webhook content is never trusted: this is how a payment is verified.</summary>
    Task<SessionLookup> GetSessionAsync(string sessionId, CancellationToken ct);

    /// <summary>Expires an open session so that it can no longer be paid.</summary>
    Task<SessionExpiry> ExpireSessionAsync(string sessionId, CancellationToken ct);
}
