using System;
using System.Linq.Expressions;
using DataAccess.Data;
using Contract = Common.Contracts.Bookings;

namespace Business.Shared;

public static partial class BookingRules
{
    /// <summary>
    /// A booking blocks a stay when it is Confirmed or CheckedIn, or Pending with a hold that has not lapsed, and
    /// <c>CheckIn &lt; checkOut</c> and <c>checkIn &lt; CheckOut</c> (same-day turnover is allowed). One expression for
    /// search, quote, checkout and every confirmation (architecture 6.1), so the worker is never needed for correctness.
    /// Inside <see cref="RoomLock"/> <paramref name="nowUtc"/> is the clock read after the lock was granted.
    /// </summary>
    public static Expression<Func<Booking, bool>> Blocks(DateOnly checkIn, DateOnly checkOut, DateTime nowUtc) =>
        b => (b.Status == BookingStatus.Confirmed
                || b.Status == BookingStatus.CheckedIn
                || (b.Status == BookingStatus.Pending && b.HoldExpiresUtc > nowUtc))
            && b.CheckIn < checkOut && checkIn < b.CheckOut;

    /// <summary>"Paid" for cancelling and refunding (architecture 3.1), so migrated paid bookings count too.</summary>
    public static bool IsPaid(Booking booking) => booking.PaymentReceivedUtc is not null || booking.LegacyIsPaid == true;

    /// <summary>Pending with a hold that has not lapsed. A hold without an expiry (old orders) counts as lapsed, as in <see cref="Blocks"/>.</summary>
    public static bool IsHoldLive(Booking booking, DateTime nowUtc) =>
        booking.Status == BookingStatus.Pending && booking.HoldExpiresUtc > nowUtc;

    /// <summary>The status to show: a Pending booking whose hold has lapsed is Expired even before the worker stores it.</summary>
    public static Contract.BookingStatus ShownStatus(Booking booking, DateTime nowUtc) =>
        booking.Status == BookingStatus.Pending && !IsHoldLive(booking, nowUtc)
            ? Contract.BookingStatus.Expired
            : booking.Status.ToContract();

    /// <summary>The last day a guest may cancel on their own: check-in minus the booking's window.</summary>
    public static DateOnly CancelByDate(DateOnly checkIn, int windowDays) => checkIn.AddDays(-windowDays);

    /// <summary>
    /// Checks a stay (FR-1) and adds a message for every field that is wrong. <paramref name="hotelToday"/> is null
    /// when no single hotel decides (search over several hotels); <paramref name="occupancy"/> is null when no single
    /// room does. A <see cref="DateOnly.MinValue"/> counts as missing, which is what a body without the date gives.
    /// </summary>
    public static void CheckStay(FieldErrors errors, DateOnly? checkIn, DateOnly? checkOut, int? guests,
        DateOnly? hotelToday, int? occupancy)
    {
        if (checkIn == DateOnly.MinValue) checkIn = null;
        if (checkOut == DateOnly.MinValue) checkOut = null;

        if (checkIn is null)
            errors.Add("checkIn", "Enter a check-in date.");
        else if (hotelToday is { } today && checkIn < today)
            errors.Add("checkIn", "Check-in cannot be in the past.");

        if (checkOut is null)
            errors.Add("checkOut", "Enter a check-out date.");
        else if (checkIn is { } from)
        {
            var nights = checkOut.Value.DayNumber - from.DayNumber;
            if (nights < 1)
                errors.Add("checkOut", "Check-out must be after check-in.");
            else if (nights > MaxNights)
                errors.Add("checkOut", $"A stay can be at most {MaxNights} nights.");
        }

        if (guests is null or < 1)
            errors.Add("guests", "Enter a number of guests, 1 or more.");
        else if (occupancy is { } sleeps && guests > sleeps)
            errors.Add("guests", sleeps == 1 ? "This room sleeps 1 guest." : $"This room sleeps at most {sleeps} guests.");
    }
}
