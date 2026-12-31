using System;

namespace Business.Payments;

/// <summary>
/// Everything a hosted checkout session is made from, all derived from the stored booking, so that a repeat request
/// always matches the first. The gateway adds the return addresses of the guest site, one card line item for
/// <see cref="AmountCents"/>, and the booking id as client reference and metadata.
/// </summary>
/// <param name="BookingId">Also the client reference of the session.</param>
/// <param name="Reference">The reference people see, <c>HB-000042</c>.</param>
/// <param name="ProductName">Shown on the payment page, for example room and hotel name.</param>
/// <param name="Description">Shown under the name, for example the dates.</param>
/// <param name="AmountCents">The booking total in cents of <paramref name="Currency"/>.</param>
/// <param name="Currency">Lower case ISO code, <c>usd</c>.</param>
/// <param name="ExpiresAtUtc">When the session stops being payable: five minutes after the hold (architecture 6.3).</param>
/// <param name="IdempotencyKey"><c>hms-checkout-{BookingId}</c>.</param>
public sealed record CheckoutSessionRequest(int BookingId, string Reference, string ProductName, string Description,
    long AmountCents, string Currency, DateTime ExpiresAtUtc, string IdempotencyKey);
