using Common.Contracts.Shared;

namespace Common.Contracts.Reviews;

/// <summary>E8. The average and the count are of visible reviews only; the average has one decimal, null without reviews.</summary>
public sealed record RoomReviews(string RoomName, decimal? AverageRating, int ReviewCount, PagedResult<ReviewItem> Reviews);
