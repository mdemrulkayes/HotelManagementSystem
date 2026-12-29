using System;
using DataAccess.Data;

namespace Business.Shared;

public static partial class BookingRules
{
    /// <summary>
    /// A verified payment arrived for a booking that cannot take it and whose status must not change (Cancelled):
    /// only a full refund is started, with its history row (architecture 6.4 step 7).
    /// </summary>
    public static void RefundPaymentOnly(Booking booking, DateTime nowUtc, ChangedBy by)
    {
        RequireRefundChange(booking, RefundState.None, RefundState.Pending);
        StartRefund(booking, nowUtc);
        Record(booking, null, RefundState.Pending, nowUtc, by);
    }
}
