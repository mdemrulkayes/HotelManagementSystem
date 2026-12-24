namespace DataAccess.Data;

/// <summary>Links a room to an amenity. Removed with the room; an amenity in use cannot be deleted.</summary>
public class RoomAmenity
{
    public int RoomId { get; set; }
    public int AmenityId { get; set; }

    public virtual HotelRoom? Room { get; set; }
    public virtual Amenity? Amenity { get; set; }
}
