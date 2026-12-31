namespace Business.Catalog;

/// <summary><see cref="Version"/> is the base64 row version; give it back when saving.</summary>
public sealed record HotelRow(int Id, string Name, string Address, string TimeZone, decimal TaxPercent,
    int CancellationWindowDays, bool IsActive, int RoomCount, string Version);
