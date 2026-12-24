using System;
using System.Collections.Generic;

namespace DataAccess.Data;

/// <summary>A property that owns rooms. Tax, cancellation window and time zone are the hotel's, not the room's.</summary>
public class Hotel
{
    public const int NameMaxLength = 200;
    public const int AddressMaxLength = 500;
    public const int TimeZoneIdMaxLength = 100;

    /// <summary>The hotel the Catalogue migration creates for rooms of an old database; the catalogue step renames it.</summary>
    public const string DefaultName = "Default hotel";

    /// <summary>Placeholder zone of the default hotel until the catalogue step applies the configured one.</summary>
    public const string DefaultTimeZoneId = "Etc/UTC";

    public int Id { get; set; }
    public string Name { get; set; } = null!;

    /// <summary>The trimmed, upper-cased name, set by the service. Unique.</summary>
    public string NormalizedName { get; set; } = null!;

    public string Address { get; set; } = "";

    /// <summary>IANA time zone id, for example <c>Europe/London</c>.</summary>
    public string TimeZoneId { get; set; } = DefaultTimeZoneId;

    public decimal TaxPercent { get; set; }
    public int CancellationWindowDays { get; set; } = 2;
    public bool IsActive { get; set; } = true;
    public byte[] RowVersion { get; set; } = [];

    public virtual ICollection<HotelRoom> Rooms { get; set; } = new HashSet<HotelRoom>();
}
