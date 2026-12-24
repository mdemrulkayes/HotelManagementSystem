using Common.Contracts.Bookings;
using Common.Contracts.Rooms;

namespace HotelManagementSystem.BlazorWasm.Core;

/// <summary>A null result means the session had ended; the shell then says so.</summary>
public interface IHotelRoomService
{
    /// <summary>The old room record, read for the booking panel only: it still carries the booked flag.</summary>
    Task<HotelRoomDTO?> GetHotelRoomDetails(int roomId);
    Task<RoomOrderDTO?> SaveRoomOrderDetails(RoomOrderDTO details);
    /// <summary>Has the API confirm the payment with the provider and mark the order paid.</summary>
    Task<RoomOrderDTO?> VerifyPayment(int orderId);
}
