using System;

namespace Common.Contracts.Catalog;

/// <summary>An active hotel as the search form offers it. <see cref="HotelToday"/> is the date in the hotel's own time zone.</summary>
public sealed record HotelOption(int Id, string Name, DateOnly HotelToday);
