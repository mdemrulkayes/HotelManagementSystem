namespace Business.Catalog;

public sealed record HotelInput(string Name, string Address, string TimeZone, decimal TaxPercent,
    int CancellationWindowDays, bool IsActive);
