using Business.Images;
using Business.Shared;
using Common.Contracts.Accounts;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>People, rows and an image folder for the catalogue tests.</summary>
internal static class CatalogData
{
    public static readonly Actor Admin = Person("admin-1", AppRoles.Admin);
    public static readonly Actor Developer = Person("dev-1", AppRoles.Developer);
    public static readonly Actor Guest = Person("guest-1", AppRoles.User);

    public static Actor Person(string id, params string[] roles) => new(id, id, roles.ToHashSet());

    public static async Task<Hotel> HotelAsync(SqlDatabase database, string name = "Grand", string zone = "Etc/UTC",
        decimal tax = 10, bool active = true)
    {
        await using var db = database.Context();
        var hotel = new Hotel
        {
            Name = name, NormalizedName = NameRules.Normalize(name), Address = "1 Main Street", TimeZoneId = zone,
            TaxPercent = tax, IsActive = active,
        };
        db.Hotels.Add(hotel);
        await db.SaveChangesAsync();
        return hotel;
    }

    public static async Task<RoomType> TypeAsync(SqlDatabase database, string name = "Standard")
    {
        await using var db = database.Context();
        var type = new RoomType { Name = name, NormalizedName = NameRules.Normalize(name) };
        db.RoomTypes.Add(type);
        await db.SaveChangesAsync();
        return type;
    }

    public static async Task<Amenity> AmenityAsync(SqlDatabase database, string name = "Wi-Fi")
    {
        await using var db = database.Context();
        var amenity = new Amenity { Name = name, NormalizedName = NameRules.Normalize(name) };
        db.Amenities.Add(amenity);
        await db.SaveChangesAsync();
        return amenity;
    }

    public static async Task<HotelRoom> RoomAsync(SqlDatabase database, Hotel hotel, RoomType type,
        string name = "Room 1", decimal rate = 100, int occupancy = 2, bool active = true, bool deleted = false,
        string[]? files = null, int[]? amenityIds = null)
    {
        await using var db = database.Context();
        var room = new HotelRoom
        {
            Name = name, NormalizedName = NameRules.Normalize(name), HotelId = hotel.Id, RoomTypeId = type.Id,
            RegularRate = rate, Occupancy = occupancy, SqrFt = 300, Details = "Details", IsActive = active,
            IsDeleted = deleted, CreatedBy = "admin-1",
        };
        var order = 0;
        foreach (var file in files ?? [])
            room.HotelRoomImages.Add(new HotelRoomImage { FileName = file, SortOrder = order++ });
        foreach (var amenityId in amenityIds ?? [])
            room.RoomAmenities.Add(new RoomAmenity { AmenityId = amenityId });
        db.HotelRooms.Add(room);
        await db.SaveChangesAsync();
        return room;
    }

    public static async Task BookingAsync(SqlDatabase database, int roomId)
    {
        await using var db = database.Context();
        db.Bookings.Add(NewBooking(roomId, "cs_test_1"));
        await db.SaveChangesAsync();
    }

    /// <summary>A valid Pending booking of a room, with no account.</summary>
    public static Booking NewBooking(int roomId, string sessionId) => new()
    {
        StripeSessionId = sessionId, RoomId = roomId, GuestName = "Ann", GuestEmail = "ann@example.test",
        CheckIn = new DateOnly(2027, 1, 10), CheckOut = new DateOnly(2027, 1, 11), Subtotal = 100, Total = 100,
        Status = BookingStatus.Pending, CancellationWindowDays = 2,
    };

    /// <summary>A real image store on a throwaway folder.</summary>
    public sealed class Images : IDisposable
    {
        public Images(SqlDatabase database, TimeProvider? time = null, params IInterceptor[] interceptors)
        {
            Root = Path.Combine(Path.GetTempPath(), "hms-images-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            Store = new ImageStore(database.Factory(interceptors),
                Options.Create(new ImageStoreOptions { Root = Root, PublicBaseUrl = "http://img.example.test:5101/" }),
                time ?? TimeProvider.System, NullLogger<ImageStore>.Instance);
        }

        public string Root { get; }
        public ImageStore Store { get; }

        /// <summary>A file of a valid PNG header and a little more.</summary>
        public string AddFile(string name = "", byte[]? content = null)
        {
            name = name.Length == 0 ? $"{Guid.NewGuid():N}.png" : name;
            File.WriteAllBytes(Path.Combine(Root, name), content ?? Png);
            return name;
        }

        public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
        public static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, true);
        }
    }
}

/// <summary>A clock the test moves.</summary>
internal sealed class ControlledTime(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public void Set(DateTimeOffset now) => _now = now;

    public override DateTimeOffset GetUtcNow() => _now;
}

/// <summary>Runs an action just before every save, to make a parallel request win a race on purpose.</summary>
internal sealed class BeforeSave(Func<Task> action) : SaveChangesInterceptor
{
    private int _used;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        // Once: the action itself saves through other contexts.
        if (Interlocked.Exchange(ref _used, 1) == 0)
            await action();
        return result;
    }
}

/// <summary>Fails the first save as a lost connection would.</summary>
internal sealed class FailFirstSave : SaveChangesInterceptor
{
    private int _used;

    public int Failures => _used;

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
        Interlocked.Exchange(ref _used, 1) == 0 ? throw new TimeoutException("simulated") : new(result);
}
