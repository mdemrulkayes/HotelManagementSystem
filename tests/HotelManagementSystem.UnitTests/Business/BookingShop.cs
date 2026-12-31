using Business.Bookings;
using Business.Images;
using Business.Payments;
using Business.Rooms;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Bookings;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using BookingStatus = DataAccess.Data.BookingStatus;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>A database with one hotel and room, a clock, a payment gateway double and the booking use cases built on them.</summary>
internal sealed class BookingShop : IAsyncDisposable
{
    /// <summary>15 June 2026, 20:00 UTC: already the 16th in Auckland, still the 15th in Pago Pago.</summary>
    public static readonly DateTimeOffset Now = new(2026, 6, 15, 20, 0, 0, TimeSpan.Zero);

    public static readonly DateOnly Day10 = new(2026, 7, 10);

    public static readonly Actor Ann = CatalogData.Person("ann", AppRoles.User);
    public static readonly Actor Bob = CatalogData.Person("bob", AppRoles.User);

    private BookingShop(SqlDatabase database, TimeProvider time, FakePaymentGateway gateway, bool registered)
    {
        Database = database;
        Time = time;
        Gateway = gateway;
        Registered = registered;
    }

    public SqlDatabase Database { get; }
    public TimeProvider Time { get; }
    public FakePaymentGateway Gateway { get; }
    private bool Registered { get; }
    public Hotel Hotel { get; private set; } = null!;
    public RoomType Type { get; private set; } = null!;
    public HotelRoom Room { get; private set; } = null!;

    public ControlledTime Clock => (ControlledTime)Time;

    public static async Task<BookingShop> OpenAsync(TimeProvider? time = null, bool gateway = true,
        string zone = "Etc/UTC", decimal tax = 10, decimal rate = 100, int occupancy = 2)
    {
        var shop = new BookingShop(await SqlDatabase.CreateAsync(), time ?? new ControlledTime(Now),
            new FakePaymentGateway(), gateway);
        shop.Hotel = await CatalogData.HotelAsync(shop.Database, "Grand", zone, tax);
        shop.Type = await CatalogData.TypeAsync(shop.Database);
        shop.Room = await CatalogData.RoomAsync(shop.Database, shop.Hotel, shop.Type, "Sea view", rate, occupancy);
        await shop.UserAsync(Ann);
        await shop.UserAsync(Bob);
        return shop;
    }

    public async Task UserAsync(Actor actor)
    {
        await using var db = Database.Context();
        db.Users.Add(new ApplicationUser
        {
            Id = actor.UserId, UserName = actor.UserId, NormalizedUserName = actor.UserId.ToUpperInvariant(),
            Email = $"{actor.UserId}@example.test", NormalizedEmail = $"{actor.UserId}@example.test".ToUpperInvariant(),
            Name = $"{actor.UserId} Guest",
        });
        await db.SaveChangesAsync();
    }

    public async Task<HotelRoom> RoomAsync(string name, decimal rate = 100, int occupancy = 2) =>
        await CatalogData.RoomAsync(Database, Hotel, Type, name, rate, occupancy);

    public RoomLock Lock() => new(Database.Factory(), Time);

    public CheckoutSession Sessions() => new(Database.Factory(), Lock(), Time, NullLogger<CheckoutSession>.Instance,
        Registered ? Gateway : null);

    public CreateBooking Create() => new(Lock(), Sessions());

    public GetBooking Get() => new(Database.Factory(), Time);

    public GetQuote Quote() => new(Database.Factory(), Time);

    public SearchRooms Search() => new(Database.Factory(), new HotelClock(Time), (_images ??= new CatalogData.Images(Database)).Store, Time);

    public Task<CheckoutResult> CheckoutAsync(Actor actor, DateOnly checkIn, DateOnly checkOut, int guests = 1,
        int? roomId = null) =>
        Create().HandleAsync(actor, new CheckoutRequest(roomId ?? Room.Id, checkIn, checkOut, guests),
            TestContext.Current.CancellationToken);

    /// <summary>A booking written straight into the table, as another process would have left it.</summary>
    public async Task<int> InsertAsync(Actor? owner, DateOnly checkIn, DateOnly checkOut, BookingStatus status,
        DateTime? holdExpiresUtc = null, int? roomId = null)
    {
        await using var db = Database.Context();
        var booking = new Booking
        {
            UserId = owner?.UserId, RoomId = roomId ?? Room.Id, GuestName = "Someone", CheckIn = checkIn,
            CheckOut = checkOut, Guests = 1, NightlyRate = 100, TaxPercent = 10, Subtotal = 100, Tax = 10, Total = 110,
            CancellationWindowDays = 2, Status = status, HoldExpiresUtc = holdExpiresUtc, CreatedUtc = Now.UtcDateTime,
        };
        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return booking.Id;
    }

    public async Task<Booking> LoadAsync(int id)
    {
        await using var db = Database.Context();
        return await db.Bookings.Include(b => b.StatusChanges).AsNoTracking().SingleAsync(b => b.Id == id);
    }

    public async Task<List<Booking>> AllAsync(int? roomId = null)
    {
        await using var db = Database.Context();
        return await db.Bookings.AsNoTracking().Where(b => roomId == null || b.RoomId == roomId).OrderBy(b => b.Id).ToListAsync();
    }

    private CatalogData.Images? _images;

    public async ValueTask DisposeAsync()
    {
        _images?.Dispose();
        await Database.DisposeAsync();
    }
}
