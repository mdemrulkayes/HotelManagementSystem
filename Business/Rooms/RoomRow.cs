using System;
using System.Collections.Generic;

namespace Business.Rooms;

/// <summary><see cref="CreatedBy"/> is the creator's name, null when the account is unknown.</summary>
public sealed record RoomRow(int Id, string? ImageUrl, string Name, int HotelId, string HotelName, string TypeName,
    IReadOnlyList<string> Amenities, int Occupancy, decimal NightlyRate, decimal SizeSqFt, bool IsActive,
    DateTime CreatedAt, string? CreatedBy, string Version);
