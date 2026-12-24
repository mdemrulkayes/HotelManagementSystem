using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace DataAccess.Data
{
    public class HotelRoomImage
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }
        public int RoomId { get; set; }

        /// <summary>The address the old version stored. Kept as data, no longer used to show the image.</summary>
        public string? LegacyUrl { get; set; }

        public const int FileNameMaxLength = 260;

        /// <summary>The file in the images folder. Null only for legacy rows whose address was null, empty or too long.</summary>
        public string? FileName { get; set; }

        public int SortOrder { get; set; }

        [ForeignKey("RoomId")]
        public virtual HotelRoom? HotelRoom { get; set; }
    }
}
