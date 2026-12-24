using System;

namespace Common.Contracts.Rooms;

/// <summary>
/// Query of E5: <c>checkIn, checkOut, guests, hotelId, typeId, amenityIds</c> (repeated), <c>maxRate, page</c>.
/// Dates and guests are optional in slice 3.
/// </summary>
public sealed record RoomSearch(DateOnly? CheckIn, DateOnly? CheckOut, int? Guests, int? HotelId, int? TypeId,
    int[]? AmenityIds, decimal? MaxRate, int Page = 1);
