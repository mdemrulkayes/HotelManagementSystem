using Common.Contracts.Bookings;
using HotelManagementSystem.BlazorWasm.Auth;
using HotelManagementSystem.BlazorWasm.Core;

namespace HotelManagementSystem.BlazorWasm.Service;

public class StripePaymentService(ApiClient api, SessionMonitor session) : IStripePaymentService
{
    public Task<StripeSessionDTO?> Checkout(StripePaymentDTO model) =>
        session.RunAsync(() => api.PostAsync<StripeSessionDTO>("StripePayment", model));
}
