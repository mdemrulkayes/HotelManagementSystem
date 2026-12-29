using System;

namespace DataAccess.Data;

/// <summary>
/// A guest's review of one finished stay (architecture 3.1). One per booking. <see cref="RoomId"/> is the booking's
/// room, copied so that a room's reviews need no join; the service sets it. A hidden review is kept, not deleted.
/// </summary>
public class Review
{
    public const int TextMaxLength = 1000;
    public const int FirstNameMaxLength = 100;
    public const int HiddenByUserIdMaxLength = 450;

    public int Id { get; set; }
    public int BookingId { get; set; }
    public int RoomId { get; set; }

    /// <summary>1 to 5.</summary>
    public int Stars { get; set; }

    public string Text { get; set; } = "";
    public string FirstName { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public bool IsHidden { get; set; }

    /// <summary>The Admin who hid it. Null while visible.</summary>
    public string? HiddenByUserId { get; set; }

    public virtual Booking? Booking { get; set; }
    public virtual HotelRoom? Room { get; set; }
}
