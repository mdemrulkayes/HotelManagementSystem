using System;

namespace Business.Shared;

/// <summary>Today's date in a hotel's own time zone (architecture 6.1).</summary>
public sealed class HotelClock(TimeProvider time)
{
    public DateOnly Today(string timeZoneId) => Today(timeZoneId, time.GetUtcNow());

    public static DateOnly Today(string timeZoneId, DateTimeOffset now) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, ZoneOf(timeZoneId)).DateTime);

    /// <summary>An id the system does not know (a zone removed from its tables) counts as UTC rather than failing every page.</summary>
    private static TimeZoneInfo ZoneOf(string timeZoneId) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var zone) ? zone : TimeZoneInfo.Utc;
}
