using System.Collections.Generic;

namespace Business.Rooms;

/// <summary><see cref="ImageFileNames"/> is the final set in display order: uploaded files and kept ones alike.</summary>
public sealed record RoomInput(int HotelId, string Name, int TypeId, IReadOnlyList<int> AmenityIds, int Occupancy,
    decimal NightlyRate, decimal SizeSqFt, string Details, IReadOnlyList<string> ImageFileNames);
