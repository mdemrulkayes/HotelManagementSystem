namespace DataAccess.Data;

/// <summary>Stored as tinyint. <see cref="Unmapped"/> exists only between the Bookings migration and the bookings upgrade step.</summary>
public enum BookingStatus : byte
{
    Unmapped = 0,
    Pending = 1,
    Confirmed = 2,
    CheckedIn = 3,
    CheckedOut = 4,
    Cancelled = 5,
    Expired = 6,
}

/// <summary>Stored as tinyint.</summary>
public enum RefundState : byte
{
    None = 0,
    Pending = 1,
    Refunded = 2,
    Failed = 3,
}
