using System.Globalization;

namespace HotelManagementSystem.BlazorWasm.Helpers;

/// <summary>Money, dates and counts as ux.md writes them. Formatting only: no amount is ever worked out here.</summary>
public static class Display
{
    public static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture) + " USD";

    /// <summary>An amount from the API with its own currency code.</summary>
    public static string Money(decimal amount, string currency) =>
        amount.ToString("0.00", CultureInfo.InvariantCulture) + " " + currency;

    public static string Count(int number, string noun) => number == 1 ? $"1 {noun}" : $"{number} {noun}s";

    /// <summary>"Tue 12 Jan 2027": a hotel date, never converted between time zones.</summary>
    public static string Date(DateOnly date) => date.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>An instant in the browser's own time zone, with date, time and zone: "Tue 12 Jan 2027, 14:30 (UTC+02:00)".</summary>
    public static string Instant(DateTime utc, TimeProvider clock)
    {
        var instant = new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
        var local = TimeZoneInfo.ConvertTime(instant, clock.LocalTimeZone);
        var offset = local.Offset;
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        return $"{local.ToString("ddd d MMM yyyy, HH:mm", CultureInfo.InvariantCulture)} (UTC{sign}{offset.Duration():hh\\:mm})";
    }

    /// <summary>"4.3 out of 5 (12 reviews)".</summary>
    public static string Rating(decimal average, int count) =>
        $"{average.ToString("0.0", CultureInfo.InvariantCulture)} out of 5 ({Count(count, "review")})";
}
