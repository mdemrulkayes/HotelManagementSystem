using System.Globalization;
using HotelManagementSystem.Components;

namespace HotelManagementSystem.BlazorWasm.Helpers;

/// <summary>
/// What the guest chose for a stay: dates, guests and optionally a hotel. It lives in the address
/// (<c>?checkIn=...&amp;checkOut=...&amp;guests=2</c>), so Back, reload and the sign-in return keep it.
/// Guests stay text so that a wrong entry can be shown and corrected.
/// </summary>
public sealed class StayForm
{
    public DateOnly? CheckIn { get; set; }
    public DateOnly? CheckOut { get; set; }
    public string? Guests { get; set; }
    public int? HotelId { get; set; }

    public int Nights => CheckIn is { } a && CheckOut is { } b ? b.DayNumber - a.DayNumber : 0;

    public int? GuestCount =>
        int.TryParse(Guests?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    public StayForm Clone() => new() { CheckIn = CheckIn, CheckOut = CheckOut, Guests = Guests, HotelId = HotelId };

    /// <summary>
    /// Messages by field name (checkIn, checkOut, guests) for what cannot be sent. <paramref name="today"/> is the
    /// hotel's, when known; the server still has the last word on dates.
    /// </summary>
    public IReadOnlyDictionary<string, string> Validate(DateOnly? today = null)
    {
        var errors = new Dictionary<string, string>();
        if (CheckIn is null) errors["checkIn"] = "Choose a check-in date.";
        else if (CheckIn < today) errors["checkIn"] = "Check-in cannot be in the past.";
        if (CheckOut is null) errors["checkOut"] = "Choose a check-out date.";
        else if (CheckIn is not null && Nights < 1) errors["checkOut"] = "Choose a date after check-in.";
        else if (Nights > DateRange.MaxNights) errors["checkOut"] = $"A stay can be at most {DateRange.MaxNights} nights.";
        if (GuestCount is null) errors["guests"] = "Enter a whole number of guests, 1 or more.";
        return errors;
    }

    public static DateOnly? ParseDate(string? text) =>
        DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    public static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The same stay as address query parts, leaving out what is not set.</summary>
    public IEnumerable<KeyValuePair<string, object?>> Query() =>
    [
        new("hotelId", HotelId),
        new("checkIn", CheckIn is { } a ? Iso(a) : null),
        new("checkOut", CheckOut is { } b ? Iso(b) : null),
        new("guests", string.IsNullOrWhiteSpace(Guests) ? null : Guests.Trim())
    ];

    /// <summary>A relative address with the stay in its query, for links that must keep the dates and guests.</summary>
    public string Link(string path, bool withHotel = false, IEnumerable<KeyValuePair<string, string>>? extra = null)
    {
        var parts = Query().Where(p => p.Value is not null && (withHotel || p.Key != "hotelId"))
            .Select(p => $"{p.Key}={Uri.EscapeDataString(Convert.ToString(p.Value, CultureInfo.InvariantCulture)!)}")
            .Concat((extra ?? []).Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
        var query = string.Join('&', parts);
        return query.Length == 0 ? path : $"{path}?{query}";
    }
}
