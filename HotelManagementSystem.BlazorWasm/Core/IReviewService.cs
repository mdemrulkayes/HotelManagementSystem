using Common.Contracts.Reviews;

namespace HotelManagementSystem.BlazorWasm.Core;

public interface IReviewService
{
    /// <summary>A room's reviews, 10 a page (E8). Visitors may call it.</summary>
    Task<RoomReviews> List(int roomId, int page);

    /// <summary>Reviews an own finished stay (E15). Null when the session is over.</summary>
    Task<ReviewItem?> Add(int bookingId, ReviewRequest request);
}
