using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace DataAccess.Setup;

/// <summary>
/// Slice 3 (DM-1, DM-8): the <c>Catalogue</c> migration moved the old rooms to a default hotel. This step gives that
/// hotel its configured name and time zone (<c>Upgrade__DefaultHotelName</c>, <c>Upgrade__DefaultHotelTimeZone</c>) and
/// reports what the migration had to change: shortened and suffixed names, and photos that cannot be shown.
/// Nothing else changes, and no record is added or removed.
/// </summary>
internal sealed class CatalogueUpgradeStep(IConfiguration configuration) : IUpgradeStep
{
    public const string DefaultHotelNameKey = "Upgrade:DefaultHotelName";
    public const string DefaultHotelTimeZoneKey = "Upgrade:DefaultHotelTimeZone";

    public string Name => "catalogue";

    public async Task<string?> RunAsync(CoreDbContext db, CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        var hotels = await db.Hotels.ToListAsync(cancellationToken);
        // The migration made one hotel, and only when rooms existed. Anything else was made by a person.
        var hotel = hotels is [{ Name: Hotel.DefaultName, TimeZoneId: Hotel.DefaultTimeZoneId, TaxPercent: 0 } only]
            ? only
            : null;
        if (hotel is not null)
            ApplyDefaultHotel(hotel, text);

        var rooms = await db.HotelRooms.AsNoTracking()
            .Select(room => new { room.Id, room.Name, room.NormalizedName, room.IsDeleted })
            .OrderBy(room => room.Id)
            .ToListAsync(cancellationToken);
        ReportText.AppendList(text, "Room names shortened to 200 characters for matching; the displayed name is unchanged",
            rooms.Where(room => room.Name.Trim().Length > 200)
                .Select(room => $"room {room.Id}{(room.IsDeleted ? " (deleted)" : "")}: {ReportText.Short(room.Name)}")
                .ToList());
        ReportText.AppendList(text,
            "Rooms that shared a name in their hotel and got a suffix for matching; the displayed name is unchanged",
            rooms.Where(room => !room.IsDeleted && room.NormalizedName.EndsWith("#" + room.Id, StringComparison.Ordinal))
                .Select(room => $"room {room.Id}: {ReportText.Short(room.Name)} (matched as ...#{room.Id})")
                .ToList());

        var images = await db.HotelRoomImages.AsNoTracking()
            .Select(image => new { image.Id, image.RoomId, image.FileName, Legacy = image.LegacyUrl })
            .OrderBy(image => image.Id)
            .ToListAsync(cancellationToken);
        var root = ImageFolder.Root(configuration);
        var noName = new List<string>();
        var missing = new List<string>();
        foreach (var image in images)
        {
            if (image.FileName is null)
                noName.Add($"photo {image.Id} of room {image.RoomId}: address "
                    + (string.IsNullOrEmpty(image.Legacy)
                        ? "empty"
                        : "unusable (" + ReportText.Short(image.Legacy) + ")")
                    + ", the fallback image shows");
            else if (!ImageFolder.Contains(root, image.FileName))
                missing.Add($"photo {image.Id} of room {image.RoomId}: {ReportText.Short(image.FileName)}");
        }

        ReportText.AppendList(text, "Photos without a usable file name; the fallback image shows", noName);
        ReportText.AppendList(text,
            $"Photos whose file is not in the images folder ({ReportText.Short(root)}); the fallback image shows until "
            + "the old files are imported (start.ps1 -ImportImages)",
            missing);

        return text.Length == 0 ? "Nothing needed attention." : text.ToString();
    }

    private void ApplyDefaultHotel(Hotel hotel, StringBuilder text)
    {
        var name = configuration[DefaultHotelNameKey]?.Trim();
        if (!string.IsNullOrEmpty(name))
        {
            if (name.Length > Hotel.NameMaxLength)
            {
                text.Append("The default hotel name is longer than ").Append(Hotel.NameMaxLength)
                    .Append(" characters and was not used.\n\n");
            }
            else
            {
                hotel.Name = name;
                hotel.NormalizedName = name.ToUpperInvariant();
            }
        }

        var zone = configuration[DefaultHotelTimeZoneKey]?.Trim();
        if (string.IsNullOrEmpty(zone))
            return;

        if (zone.Length <= Hotel.TimeZoneIdMaxLength && Exists(zone))
            hotel.TimeZoneId = zone;
        else
            text.Append("The default hotel time zone '").Append(ReportText.Short(zone))
                .Append("' is not known on this machine and was not used; the hotel keeps ")
                .Append(Hotel.DefaultTimeZoneId).Append(".\n\n");
    }

    private static bool Exists(string zone)
    {
        try
        {
            TimeZoneInfo.FindSystemTimeZoneById(zone);
            return true;
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return false;
        }
    }
}
