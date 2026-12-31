using System.Collections.Generic;

namespace DataAccess.Data;

public class Amenity
{
    public const int NameMaxLength = 100;

    public int Id { get; set; }
    public string Name { get; set; } = null!;

    /// <summary>The trimmed, upper-cased name, set by the service. Unique.</summary>
    public string NormalizedName { get; set; } = null!;

    public virtual ICollection<RoomAmenity> RoomAmenities { get; set; } = new HashSet<RoomAmenity>();
}
