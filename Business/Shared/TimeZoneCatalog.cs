using System;
using System.Collections.Generic;
using System.Linq;

namespace Business.Shared;

/// <summary>The IANA time zones a hotel can have.</summary>
public static class TimeZoneCatalog
{
    private static readonly Lazy<IReadOnlyList<(string Id, TimeSpan Offset)>> Zones = new(Load);

    /// <summary>Every IANA zone the system knows, plus UTC, ordered by id.</summary>
    public static IReadOnlyList<(string Id, TimeSpan Offset)> All => Zones.Value;

    public static bool IsKnown(string? id) =>
        !string.IsNullOrWhiteSpace(id) && (All.Any(z => z.Id == id)
            || (id.Contains('/') && TimeZoneInfo.TryFindSystemTimeZoneById(id, out _)));

    private static IReadOnlyList<(string, TimeSpan)> Load()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal) { "UTC", "Etc/UTC" };
        foreach (var zone in TimeZoneInfo.GetSystemTimeZones())
        {
            var id = zone.Id;
            if (!id.Contains('/') && TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana))
                id = iana;
            if (id.Contains('/'))
                ids.Add(id);
        }

        return ids.Order(StringComparer.Ordinal)
            .Select(id => (id, TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone.BaseUtcOffset : TimeSpan.Zero))
            .ToList();
    }
}
