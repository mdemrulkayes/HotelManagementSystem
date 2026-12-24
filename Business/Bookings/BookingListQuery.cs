using Common.Contracts.Bookings;

namespace Business.Bookings;

/// <summary>
/// Filters of the admin list, 25 a page, newest first. <paramref name="EmailFailedOnly"/> needs the email table and is
/// ignored until it exists.
/// </summary>
public sealed record BookingListQuery(int? HotelId, BookingStatus? Status, bool NeedsReviewOnly, bool EmailFailedOnly, int Page);
