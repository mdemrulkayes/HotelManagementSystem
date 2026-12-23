using Common.Contracts.Bookings;
using HotelManagementSystem.BlazorWasm.Core;
using Microsoft.AspNetCore.Components;

namespace HotelManagementSystem.BlazorWasm.Service;

public class StripePaymentService(ApiClient api, IAuthenticationService authentication, NavigationManager navigation)
    : IStripePaymentService
{
    public Task<StripeSessionDTO?> Checkout(StripePaymentDTO model) => authentication.RunAsync(navigation,
        token => api.PostAsync<StripeSessionDTO>("StripePayment", model, token));
}
