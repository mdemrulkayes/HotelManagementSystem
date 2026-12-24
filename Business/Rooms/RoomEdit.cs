using System.Collections.Generic;
using Common.Contracts.Rooms;

namespace Business.Rooms;

public sealed record RoomEdit(int Id, int HotelId, string Name, int TypeId, IReadOnlyList<int> AmenityIds, int Occupancy,
    decimal NightlyRate, decimal SizeSqFt, string Details, IReadOnlyList<RoomImage> Images, bool HasBookings, string Version);
