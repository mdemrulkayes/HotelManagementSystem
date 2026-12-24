using System;
using System.Collections.Generic;

namespace Common.Contracts.Rooms;

public sealed record RoomDetails(int RoomId, string Name, int HotelId, string HotelName, string HotelAddress,
    DateOnly HotelToday, string TypeName, IReadOnlyList<string> Amenities, string Details, decimal SizeSqFt,
    int Occupancy, decimal NightlyRate, IReadOnlyList<string> ImageUrls, decimal? AverageRating, int ReviewCount);
