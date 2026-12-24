using System.Collections.Generic;

namespace Common.Contracts.Catalog;

/// <summary>What the search form offers (E4). Active hotels only.</summary>
public sealed record SearchOptions(IReadOnlyList<HotelOption> Hotels, IReadOnlyList<LookupItem> RoomTypes,
    IReadOnlyList<LookupItem> Amenities);
