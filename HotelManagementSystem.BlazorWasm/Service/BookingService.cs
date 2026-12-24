using Common.Contracts.Bookings;
using HotelManagementSystem.BlazorWasm.Auth;
using HotelManagementSystem.BlazorWasm.Core;

namespace HotelManagementSystem.BlazorWasm.Service;

public class BookingService(ApiClient api, SessionMonitor session) : IBookingService
{
    public Task<CheckoutResult?> Checkout(CheckoutRequest request) =>
        session.RunAsync(() => api.PostAsync<CheckoutResult>("bookings", request));

    public Task<BookingResult?> Get(int bookingId) =>
        session.RunAsync(() => api.GetAsync<BookingResult>($"bookings/{bookingId}"));

    public Task<BookingResult?> CheckPayment(int bookingId) =>
        session.RunAsync(() => api.PostAsync<BookingResult>($"bookings/{bookingId}/check-payment"));

    public Task<BookingResult?> Abandon(int bookingId) =>
        session.RunAsync(() => api.PostAsync<BookingResult>($"bookings/{bookingId}/abandon"));
}
