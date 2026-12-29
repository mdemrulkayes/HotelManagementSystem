using Common.Contracts.Bookings;
using Common.Contracts.Shared;

namespace HotelManagementSystem.BlazorWasm.Core;

/// <summary>
/// Booking endpoints E9 and E11 to E13. Every amount and status comes from the API. A null result means the session
/// had ended; the shell then says so.
/// </summary>
public interface IBookingService
{
    /// <summary>E9: holds the room and returns the address of the payment page.</summary>
    Task<CheckoutResult?> Checkout(CheckoutRequest request);
    /// <summary>E11.</summary>
    Task<BookingResult?> Get(int bookingId);
    /// <summary>E12: has the API ask Stripe about the payment of this booking.</summary>
    Task<BookingResult?> CheckPayment(int bookingId);
    /// <summary>E13: the guest left the payment page without paying.</summary>
    Task<BookingResult?> Abandon(int bookingId);
    /// <summary>E10: the caller's bookings, newest first, 20 a page.</summary>
    Task<PagedResult<MyBooking>?> List(int page);
    /// <summary>E14: cancels a Confirmed booking inside its window and returns it as it is now.</summary>
    Task<MyBooking?> Cancel(int bookingId);
}
