using System.Linq;
using Common.Contracts.Rooms;
using DataAccess.Data;

namespace Business.Rooms;

public static class RoomMapping
{
    /// <summary>Total days and amount depend on the stay and are filled in by the caller.</summary>
    public static HotelRoomDTO ToDto(this HotelRoom room) => new()
    {
        Id = room.Id,
        Name = room.Name ?? "",
        Occupancy = room.Occupancy,
        RegularRate = room.RegularRate,
        Details = room.Details ?? "",
        SqrFt = room.SqrFt,
        IsActive = room.IsActive,
        IsBooked = room.IsBooked,
        IsDeleted = room.IsDeleted,
        CreatedBy = room.CreatedBy,
        CreatedDate = room.CreatedDate,
        UpdatedBy = room.UpdatedBy,
        UpdatedDate = room.UpdatedDate,
        DeletedBy = room.DeletedBy,
        DeletedDate = room.DeletedDate,
        HotelRoomImages = room.HotelRoomImages?.Select(ToDto).ToList() ?? [],
    };

    public static HotelRoomImageDTO ToDto(this HotelRoomImage image) => new()
    {
        Id = image.Id,
        RoomId = image.RoomId,
        RoomImageUrl = image.LegacyUrl,
    };

    /// <summary>The edit form model of a room. Image addresses are set by the form itself.</summary>
    public static HotelRoomRequestDTO ToRequest(this HotelRoomDTO room) => new()
    {
        Id = room.Id,
        Name = room.Name,
        Occupancy = room.Occupancy,
        RegularRate = room.RegularRate,
        Details = room.Details,
        SqrFt = room.SqrFt,
        IsActive = room.IsActive,
        IsBooked = room.IsBooked,
    };

    /// <summary>Copies the editable fields. Images are stored through the image repository, and the booked flag belongs to bookings.</summary>
    public static void ApplyTo(this HotelRoomRequestDTO request, HotelRoom room)
    {
        room.Name = request.Name;
        // Temporary, until the room service of slice 3 sets it: trimmed, upper-cased, as the table column holds.
        var normalized = (request.Name ?? "").Trim().ToUpperInvariant();
        room.NormalizedName = normalized.Length > 200 ? normalized[..200] : normalized;
        room.Occupancy = request.Occupancy;
        room.RegularRate = request.RegularRate;
        room.Details = request.Details;
        room.SqrFt = request.SqrFt;
        room.IsActive = request.IsActive;
    }
}
