using Common.Contracts.Bookings;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;

namespace HotelManagementSystem.BlazorWasm.Core;

/// <summary>A null result means the session had ended and the user was sent to sign in.</summary>
public interface IHotelRoomService
{
    Task<IReadOnlyList<HotelRoomDTO>> GetHotelRooms();
    Task<HotelRoomDTO?> GetHotelRoomDetails(int roomId);
    Task<SuccessModel?> MarkAsBooked(int roomId);
    Task<RoomOrderDTO?> SaveRoomOrderDetails(RoomOrderDTO details);
    Task<RoomOrderDTO?> MarkPaymentSuccessful(RoomOrderDTO details);
}
