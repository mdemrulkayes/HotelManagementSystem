using System.Globalization;

namespace HotelManagementSystem.Components;

/// <summary>
/// What a <see cref="FilterPanel"/> edits. Guests and rate stay text so that a wrong entry (typed or from an
/// address) can be shown and corrected instead of being dropped.
/// </summary>
public sealed class RoomFilterValues
{
    public int? HotelId { get; set; }
    public int? TypeId { get; set; }
    public List<int> AmenityIds { get; set; } = [];
    public string? MaxRate { get; set; }
    public string? Guests { get; set; }

    /// <summary>How many filters are set. Each chosen amenity counts once.</summary>
    public int ActiveCount =>
        (HotelId is null ? 0 : 1) + (TypeId is null ? 0 : 1) + AmenityIds.Count
        + (string.IsNullOrWhiteSpace(MaxRate) ? 0 : 1) + (string.IsNullOrWhiteSpace(Guests) ? 0 : 1);

    public int? GuestCount => int.TryParse(Guests?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    public decimal? MaxRateAmount =>
        decimal.TryParse(MaxRate?.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    public RoomFilterValues Clone() => new()
    {
        HotelId = HotelId, TypeId = TypeId, AmenityIds = [.. AmenityIds], MaxRate = MaxRate, Guests = Guests
    };

    public bool SameAs(RoomFilterValues other) =>
        HotelId == other.HotelId && TypeId == other.TypeId && MaxRate == other.MaxRate && Guests == other.Guests
        && AmenityIds.Order().SequenceEqual(other.AmenityIds.Order());

    /// <summary>Messages by field name ("guests", "maxRate"). Empty when every entry is usable.</summary>
    public IReadOnlyDictionary<string, string> Validate()
    {
        var errors = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(Guests) && GuestCount is null)
            errors["guests"] = "Enter a whole number of guests, 1 or more.";
        if (!string.IsNullOrWhiteSpace(MaxRate) && MaxRateAmount is null)
            errors["maxRate"] = "Enter a rate above 0, for example 150 or 99.50.";
        return errors;
    }
}
