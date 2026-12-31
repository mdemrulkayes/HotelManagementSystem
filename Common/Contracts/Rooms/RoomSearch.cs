using System;

namespace Common.Contracts.Rooms;

/// <summary>
/// Query of E5: <c>checkIn, checkOut, guests, hotelId, typeId, amenityIds</c> (repeated), <c>maxRate, page</c>.
/// Check-in, check-out and guests are required; the rest filter.
/// </summary>
public sealed record RoomSearch(DateOnly? CheckIn, DateOnly? CheckOut, int? Guests, int? HotelId, int? TypeId,
    int[]? AmenityIds, decimal? MaxRate, int Page = 1);
