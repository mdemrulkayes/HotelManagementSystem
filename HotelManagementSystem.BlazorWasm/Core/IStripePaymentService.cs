using Common.Contracts.Bookings;

namespace HotelManagementSystem.BlazorWasm.Core;

public interface IStripePaymentService
{
    /// <summary>Null means the session had ended; the shell then says so.</summary>
    Task<StripeSessionDTO?> Checkout(StripePaymentDTO model);
}
