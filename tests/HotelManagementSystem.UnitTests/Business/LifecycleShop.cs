using Business.Bookings;
using Business.Shared;
using Common.Contracts.Accounts;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using BookingStatus = DataAccess.Data.BookingStatus;
using RefundState = DataAccess.Data.RefundState;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>The booking lifecycle use cases of slice 5 on a real database, with bookings written straight into the table.</summary>
internal sealed class LifecycleShop : IAsyncDisposable
{
    public static readonly Actor Admin = CatalogData.Admin;
    public static readonly Actor Developer = CatalogData.Developer;
    public static readonly Actor Both = CatalogData.Person("both", AppRoles.User, AppRoles.Admin);

    private readonly CatalogData.Images _images;

    private LifecycleShop(BookingShop shop)
    {
        Shop = shop;
        _images = new CatalogData.Images(shop.Database);
    }

    public BookingShop Shop { get; }
    public SqlDatabase Database => Shop.Database;
    public ControlledTime Clock => Shop.Clock;

    public static async Task<LifecycleShop> OpenAsync(string zone = "Etc/UTC")
    {
        var shop = new LifecycleShop(await BookingShop.OpenAsync(zone: zone));
        await shop.Shop.UserAsync(Both);
        return shop;
    }

    public CancelBooking Cancel(params IInterceptor[] interceptors) =>
        new(Database.Factory(interceptors), Clock, NullLogger<CancelBooking>.Instance);

    public CheckInBooking CheckIn() => new(Database.Factory(), Clock);
    public CheckOutBooking CheckOut() => new(Database.Factory(), Clock);
    public RetryRefund Retry() => new(Database.Factory(), Clock);

    public BookingAdminService Admins(params IInterceptor[] interceptors) =>
        new(Database.Factory(interceptors), Clock, CheckIn(), CheckOut(), Cancel(interceptors), Retry());

    public ListMyBookings List() => new(Database.Factory(), _images.Store, Clock);
    public GetMyBooking GetMine() => new(Database.Factory(), _images.Store, Clock);

    /// <summary>A booking with every field a new booking has. Paid unless it is Pending.</summary>
    public async Task<int> AddAsync(BookingStatus status = BookingStatus.Confirmed, Actor? owner = null,
        DateOnly? checkIn = null, int nights = 2, int window = 2, bool? paid = null, RefundState refund = RefundState.None,
        Action<Booking>? tweak = null, int? roomId = null)
    {
        var start = checkIn ?? new DateOnly(2026, 6, 25);
        var isPaid = paid ?? status != BookingStatus.Pending;
        var tag = Guid.NewGuid().ToString("N");
        await using var db = Database.Context();
        var booking = new Booking
        {
            UserId = (owner ?? BookingShop.Ann).UserId, RoomId = roomId ?? Shop.Room.Id, GuestName = "Ann Guest",
            GuestEmail = "ann@example.test", CheckIn = start, CheckOut = start.AddDays(nights), Guests = 2,
            NightlyRate = 100, TaxPercent = 10, Subtotal = 100 * nights, Tax = 10 * nights, Total = 110 * nights,
            CancellationWindowDays = window, Status = status, RefundState = refund,
            HoldExpiresUtc = status == BookingStatus.Pending ? BookingShop.Now.UtcDateTime.AddMinutes(30) : null,
            CreatedUtc = BookingShop.Now.UtcDateTime, StripeSessionId = "cs_test_" + tag,
            PaymentIntentId = isPaid ? "pi_" + tag : null,
            PaymentReceivedUtc = isPaid ? BookingShop.Now.UtcDateTime : null,
            PaymentSettledUtc = isPaid ? BookingShop.Now.UtcDateTime : null,
        };
        tweak?.Invoke(booking);
        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return booking.Id;
    }

    /// <summary>A booking as the migration leaves an old order: no rate, guests or creation time, paid by the old flag.</summary>
    public Task<int> AddMigratedAsync(Actor? owner, decimal total = 250, DateOnly? checkIn = null, int nights = 2,
        BookingStatus status = BookingStatus.Confirmed, bool? paid = true) =>
        AddAsync(status, owner, checkIn, nights, tweak: b =>
        {
            b.NightlyRate = null;
            b.Guests = null;
            b.CreatedUtc = null;
            b.StripeSessionId = null;
            b.PaymentIntentId = null;
            b.PaymentReceivedUtc = null;
            b.PaymentSettledUtc = BookingShop.Now.UtcDateTime;
            b.LegacyIsPaid = paid;
            b.TaxPercent = 0;
            b.Tax = 0;
            b.Subtotal = total;
            b.Total = total;
            b.GuestEmail = null;
            if (owner is null)
                b.UserId = null;
            b.LegacyUserId = owner is null ? "gone-user" : null;
            b.CancellationWindowDays = 2;
        });

    public Task<Booking> LoadAsync(int id) => Shop.LoadAsync(id);

    public async Task SetAsync(int id, Action<Booking> change)
    {
        await using var db = Database.Context();
        var booking = await db.Bookings.SingleAsync(b => b.Id == id);
        change(booking);
        await db.SaveChangesAsync();
    }

    public async Task<string> VersionAsync(int id) => RowVersions.Encode((await LoadAsync(id)).RowVersion);

    public ValueTask DisposeAsync()
    {
        _images.Dispose();
        return Shop.DisposeAsync();
    }
}
