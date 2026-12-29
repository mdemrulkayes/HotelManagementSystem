using Business.Reviews;
using Business.Shared;
using Common.Contracts.Reviews;
using DataAccess.Data;
using HotelManagementSystem.UnitTests.Business;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using BookingStatus = DataAccess.Data.BookingStatus;

namespace HotelManagementSystem.UnitTests.Reviews;

/// <summary>A real database with bookings of Ann (and Bob) and the review use cases on it.</summary>
internal sealed class ReviewShop : IAsyncDisposable
{
    public static readonly Actor Ann = BookingShop.Ann;
    public static readonly Actor Bob = BookingShop.Bob;
    public static readonly Actor Admin = CatalogData.Admin;

    private ReviewShop(LifecycleShop shop) => Shop = shop;

    public LifecycleShop Shop { get; }
    public SqlDatabase Database => Shop.Database;
    public ControlledTime Clock => Shop.Clock;

    public static async Task<ReviewShop> OpenAsync()
    {
        var shop = await LifecycleShop.OpenAsync();
        await shop.Shop.UserAsync(Admin);
        return new ReviewShop(shop);
    }

    public AddReview Add(params IInterceptor[] interceptors) => new(Database.Factory(interceptors), Clock);
    public ListRoomReviews List() => new(Database.Factory());
    public ReviewAdminService Admins() => new(Database.Factory());

    public Task<int> StayAsync(BookingStatus status = BookingStatus.CheckedOut, Actor? owner = null, int? roomId = null,
        string guestName = "Ann Guest") =>
        Shop.AddAsync(status, owner, roomId: roomId, tweak: b => b.GuestName = guestName);

    /// <summary>A review written straight into the table, as it would be after an earlier post.</summary>
    public async Task<int> ReviewAsync(int bookingId, int stars = 5, string text = "Lovely", bool hidden = false,
        DateTime? at = null, string firstName = "Ann")
    {
        await using var db = Database.Context();
        var roomId = (await db.Bookings.SingleAsync(b => b.Id == bookingId)).RoomId;
        var review = new Review
        {
            BookingId = bookingId, RoomId = roomId, Stars = stars, Text = text, FirstName = firstName,
            CreatedUtc = at ?? BookingShop.Now.UtcDateTime, IsHidden = hidden,
        };
        db.Reviews.Add(review);
        await db.SaveChangesAsync();
        return review.Id;
    }

    public async Task<List<Review>> StoredAsync()
    {
        await using var db = Database.Context();
        return await db.Reviews.AsNoTracking().OrderBy(r => r.Id).ToListAsync();
    }

    public ValueTask DisposeAsync() => Shop.DisposeAsync();
}
