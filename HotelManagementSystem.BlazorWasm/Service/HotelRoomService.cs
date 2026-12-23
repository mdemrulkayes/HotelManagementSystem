using Common.Contracts.Bookings;
using Common.Contracts.Rooms;
using HotelManagementSystem.BlazorWasm.Auth;
using HotelManagementSystem.BlazorWasm.Core;

namespace HotelManagementSystem.BlazorWasm.Service;

public class HotelRoomService(ApiClient api, SessionMonitor session) : IHotelRoomService
{
    public async Task<IReadOnlyList<HotelRoomDTO>> GetHotelRooms() =>
        await api.GetAsync<List<HotelRoomDTO>>("hotelrooms");

    public Task<HotelRoomDTO?> GetHotelRoomDetails(int roomId) =>
        session.RunAsync(() => api.GetAsync<HotelRoomDTO>($"hotelrooms/{roomId}"));

    public Task<RoomOrderDTO?> SaveRoomOrderDetails(RoomOrderDTO details) =>
        session.RunAsync(() => api.PostAsync<RoomOrderDTO>("roomorder", details));

    public Task<RoomOrderDTO?> VerifyPayment(int orderId) =>
        session.RunAsync(() => api.PostAsync<RoomOrderDTO>($"roomorder/{orderId}/verify"));
}
