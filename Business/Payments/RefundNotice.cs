using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Payments;

/// <summary>
/// A refund notice from the provider (<c>refund.updated</c>, <c>refund.failed</c>, <c>charge.refunded</c>). It only wakes
/// the refund worker: the notice's content is used to find the booking and nothing else, and the refund is read again
/// from the provider by <see cref="ProcessRefund"/>. Unknown ids and bookings without a pending refund change nothing.
/// </summary>
public sealed class RefundNotice(IDbContextFactory<CoreDbContext> contexts, TimeProvider time)
{
    /// <returns>How many pending refunds were made due now.</returns>
    public async Task<int> HandleAsync(string? refundId, string? paymentIntentId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refundId) && string.IsNullOrWhiteSpace(paymentIntentId))
            return 0;
        if (refundId?.Length > Booking.RefundIdMaxLength || paymentIntentId?.Length > Booking.PaymentIntentIdMaxLength)
            return 0;

        var now = time.GetUtcNow().UtcDateTime;
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Bookings
            .Where(b => b.RefundState == RefundState.Pending && b.RefundNextTryUtc > now
                && ((refundId != null && b.RefundId == refundId) || (paymentIntentId != null && b.PaymentIntentId == paymentIntentId)))
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.RefundNextTryUtc, now), ct);
    }
}
