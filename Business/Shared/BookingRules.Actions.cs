using System;
using DataAccess.Data;

namespace Business.Shared;

public static partial class BookingRules
{
    /// <summary>
    /// What may be done to a booking at <paramref name="hotelToday"/>, the date in its hotel's time zone (HT-03). The
    /// DTOs and the use cases both read this, so a button and its refusal cannot disagree.
    /// </summary>
    public static BookingActions Actions(Booking booking, DateOnly hotelToday, CancelRule cancelRule) => new(
        CanCheckIn(booking, hotelToday), CanCheckOut(booking), CanCancel(booking, hotelToday, cancelRule), CanRetryRefund(booking));

    /// <summary>A Confirmed booking, from its arrival date until the day before departure (FR-10).</summary>
    public static ActionState CanCheckIn(Booking booking, DateOnly hotelToday)
    {
        if (booking.Status != BookingStatus.Confirmed)
            return ActionState.No("Only a confirmed booking can be checked in.");
        if (hotelToday < booking.CheckIn)
            return ActionState.No($"Check-in opens on {booking.CheckIn:d MMM yyyy}.");
        if (hotelToday >= booking.CheckOut)
            return ActionState.No("The stay has already ended.");
        return ActionState.Yes;
    }

    public static ActionState CanCheckOut(Booking booking) =>
        booking.Status == BookingStatus.CheckedIn
            ? ActionState.Yes
            : ActionState.No("Only a checked-in booking can be checked out.");

    /// <summary>
    /// A Confirmed booking. The owner only while <c>hotelToday &lt;= check-in - window</c>, the window being the one
    /// fixed on the booking (TX-02); an admin at any time (FR-9).
    /// </summary>
    public static ActionState CanCancel(Booking booking, DateOnly hotelToday, CancelRule rule)
    {
        if (booking.Status != BookingStatus.Confirmed)
            return ActionState.No("Only a confirmed booking can be cancelled.");
        if (rule == CancelRule.Owner)
        {
            var lastDay = CancelByDate(booking.CheckIn, booking.CancellationWindowDays);
            if (hotelToday > lastDay)
                return ActionState.No($"Free cancellation ended on {lastDay:d MMM yyyy}. Contact the hotel to cancel.");
        }

        return ActionState.Yes;
    }

    public static ActionState CanRetryRefund(Booking booking) =>
        booking.RefundState == RefundState.Failed
            ? ActionState.Yes
            : ActionState.No("Only a failed refund can be retried.");
}
