using Common.Contracts.Reviews;
using HotelManagementSystem.BlazorWasm.Auth;
using HotelManagementSystem.BlazorWasm.Core;

namespace HotelManagementSystem.BlazorWasm.Service;

public class ReviewService(ApiClient api, SessionMonitor session) : IReviewService
{
    public Task<RoomReviews> List(int roomId, int page) => api.GetAsync<RoomReviews>($"rooms/{roomId}/reviews?page={page}");

    public Task<ReviewItem?> Add(int bookingId, ReviewRequest request) =>
        session.RunAsync(() => api.PostAsync<ReviewItem>($"bookings/{bookingId}/review", request));
}
