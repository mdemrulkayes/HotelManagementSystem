using Common.Contracts.Bookings;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorWasm.Core;
using Microsoft.AspNetCore.Components;

namespace HotelManagementSystem.BlazorWasm.Service;

public class HotelRoomService(ApiClient api, IAuthenticationService authentication, NavigationManager navigation)
    : IHotelRoomService
{
    public async Task<IReadOnlyList<HotelRoomDTO>> GetHotelRooms() =>
        await api.GetAsync<List<HotelRoomDTO>>("hotelrooms");

    public Task<HotelRoomDTO?> GetHotelRoomDetails(int roomId) => authentication.RunAsync(navigation,
        token => api.GetAsync<HotelRoomDTO>($"hotelrooms/{roomId}", token));

    public async Task<SuccessModel?> MarkAsBooked(int roomId)
    {
        var room = await GetHotelRoomDetails(roomId);
        return room is null
            ? null
            : await authentication.RunAsync(navigation,
                token => api.PostAsync<SuccessModel>("hotelrooms/mark_as_booked", room, token));
    }

    public Task<RoomOrderDTO?> SaveRoomOrderDetails(RoomOrderDTO details) => authentication.RunAsync(navigation,
        token => api.PostAsync<RoomOrderDTO>("roomorder", details, token));

    public Task<RoomOrderDTO?> MarkPaymentSuccessful(RoomOrderDTO details) => authentication.RunAsync(navigation,
        token => api.PostAsync<RoomOrderDTO>("RoomOrder/mark_payment_successful", details, token));
}
