using System.Collections.Generic;

namespace Common.Contracts.Rooms;

public sealed record RoomSummary(int RoomId, string Name, int HotelId, string HotelName, string TypeName,
    IReadOnlyList<string> Amenities, int Occupancy, string? ImageUrl, decimal NightlyRate, int Nights,
    decimal Subtotal, decimal TaxPercent, decimal Tax, decimal Total, string Currency,
    decimal? AverageRating, int ReviewCount);
