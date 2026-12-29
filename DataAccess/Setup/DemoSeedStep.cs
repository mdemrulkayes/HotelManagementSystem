using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace DataAccess.Setup;

/// <summary>
/// Slice 3 (AC-M6-02): two hotels in different time zones with different tax, rooms with types, amenities and
/// photos. Runs only when <c>Seed__Demo=true</c> and no hotel exists, so an upgraded installation is never touched and
/// a second run does nothing. It is recorded only when it really ran. Demo people are made in Keycloak, not here.
/// </summary>
internal sealed class DemoSeedStep(IConfiguration configuration) : IUpgradeStep
{
    public const string EnabledKey = "Seed:Demo";
    private const string ResourcePrefix = "DataAccess.DemoImages.";

    public string Name => "demo-seed";

    private sealed record DemoRoom(string Name, string Type, string Details, int Occupancy, decimal Rate, decimal SqrFt,
        string[] Amenities, string[] Images);

    private sealed record DemoHotel(string Name, string Address, string TimeZoneId, decimal Tax, DemoRoom[] Rooms);

    private static readonly DemoHotel[] Hotels =
    [
        new("Harbour Lights Hotel", "12 Quay Street, London", "Europe/London", 20m,
        [
            new("Harbour Suite", "Suite", "A corner suite with a view of the water, a sitting area and a large bed.",
                3, 240m, 560m, ["Wi-Fi", "Air conditioning", "Breakfast included", "Balcony"],
                ["demo-room-1.png", "demo-room-5.png"]),
            new("Garden Double", "Standard", "A quiet double room facing the garden.",
                2, 120m, 260m, ["Wi-Fi", "Breakfast included"], ["demo-room-2.png"]),
        ]),
        new("Desert Rose Resort", "800 Mesa Road, Phoenix", "America/Phoenix", 8.6m,
        [
            new("Dune Deluxe", "Deluxe", "A deluxe room with warm colours and a private terrace.",
                2, 180m, 365m, ["Wi-Fi", "Air conditioning", "Pool access", "Parking"],
                ["demo-room-3.png", "demo-room-6.png"]),
            new("Cactus Single", "Standard", "A compact single room close to the pool.",
                1, 90m, 170m, ["Wi-Fi", "Air conditioning", "Pool access"], ["demo-room-4.png"]),
        ]),
    ];

    public async Task<string?> RunAsync(CoreDbContext db, CancellationToken cancellationToken)
    {
        if (!bool.TryParse(configuration[EnabledKey], out var enabled) || !enabled)
            return null;
        if (await db.Hotels.AnyAsync(cancellationToken))
            return null;

        var root = ImageFolder.Root(configuration);
        var written = WriteImages(root);

        var types = await db.RoomTypes.ToDictionaryAsync(type => type.NormalizedName, cancellationToken);
        var amenities = await db.Amenities.ToDictionaryAsync(amenity => amenity.NormalizedName, cancellationToken);
        var now = DateTime.UtcNow;
        var rooms = 0;
        foreach (var demo in Hotels)
        {
            var hotel = new Hotel
            {
                Name = demo.Name,
                NormalizedName = demo.Name.ToUpperInvariant(),
                Address = demo.Address,
                TimeZoneId = demo.TimeZoneId,
                TaxPercent = demo.Tax,
            };
            db.Hotels.Add(hotel);
            foreach (var room in demo.Rooms)
            {
                var entity = new HotelRoom
                {
                    Hotel = hotel,
                    RoomType = Get(types, room.Type, name => new RoomType { Name = name, NormalizedName = name.ToUpperInvariant() }, db.RoomTypes),
                    Name = room.Name,
                    NormalizedName = room.Name.ToUpperInvariant(),
                    Details = room.Details,
                    Occupancy = room.Occupancy,
                    RegularRate = room.Rate,
                    SqrFt = room.SqrFt,
                    CreatedDate = now,
                    UpdatedDate = now,
                    DeletedDate = now,
                };
                foreach (var amenity in room.Amenities)
                    entity.RoomAmenities.Add(new RoomAmenity
                    {
                        Amenity = Get(amenities, amenity, name => new Amenity { Name = name, NormalizedName = name.ToUpperInvariant() }, db.Amenities),
                    });
                var order = 0;
                foreach (var file in room.Images)
                    entity.HotelRoomImages.Add(new HotelRoomImage { FileName = file, SortOrder = order++ });
                db.HotelRooms.Add(entity);
                rooms++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return new StringBuilder("Demo data added: ").Append(Hotels.Length).Append(" hotels, ").Append(rooms)
            .Append(" rooms, ").Append(written).Append(" photo files written to ").Append(ReportText.Short(root))
            .Append(".\n").ToString();
    }

    private static T Get<T>(System.Collections.Generic.Dictionary<string, T> known, string name, Func<string, T> create,
        DbSet<T> set) where T : class
    {
        var key = name.ToUpperInvariant();
        if (known.TryGetValue(key, out var existing))
            return existing;

        var created = create(name);
        set.Add(created);
        known[key] = created;
        return created;
    }

    /// <summary>Writes each illustration that is not in the folder yet and returns how many it wrote.</summary>
    private static int WriteImages(string root)
    {
        Directory.CreateDirectory(root);
        var assembly = typeof(DemoSeedStep).Assembly;
        var written = 0;
        foreach (var resource in assembly.GetManifestResourceNames()
                     .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            var path = Path.Combine(root, resource[ResourcePrefix.Length..]);
            if (File.Exists(path))
                continue;

            using var source = assembly.GetManifestResourceStream(resource)!;
            using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            source.CopyTo(target);
            written++;
        }

        return written;
    }
}
