using Common.Contracts.Bookings;

namespace HotelManagementSystem.BlazorWasm.Core;

public interface IStripePaymentService
{
    /// <summary>Null means the session had ended and the user was sent to sign in.</summary>
    Task<StripeSessionDTO?> Checkout(StripePaymentDTO model);
}
