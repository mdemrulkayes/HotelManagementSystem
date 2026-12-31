using System.Globalization;

namespace Business.Shared;

/// <summary>Names of hotels, rooms, types and amenities are unique ignoring case and outer spaces.</summary>
public static class NameRules
{
    /// <summary>The value stored in <c>NormalizedName</c>: trimmed and upper-cased.</summary>
    public static string Normalize(string name) => name.Trim().ToUpper(CultureInfo.InvariantCulture);
}
