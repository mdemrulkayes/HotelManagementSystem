using System.Collections.Generic;

namespace DataAccess.Data;

public class RoomType
{
    public const int NameMaxLength = 100;

    /// <summary>The type every room of an old database gets.</summary>
    public const string DefaultName = "Standard";

    public int Id { get; set; }
    public string Name { get; set; } = null!;

    /// <summary>The trimmed, upper-cased name, set by the service. Unique.</summary>
    public string NormalizedName { get; set; } = null!;

    public virtual ICollection<HotelRoom> Rooms { get; set; } = new HashSet<HotelRoom>();
}
