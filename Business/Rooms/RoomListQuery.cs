namespace Business.Rooms;

/// <summary>25 a page, from page 1. Deleted rooms are never listed.</summary>
public sealed record RoomListQuery(int? HotelId, bool? IsActive, RoomSort Sort, bool Descending, int Page);
