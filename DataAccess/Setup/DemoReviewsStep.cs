using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace DataAccess.Setup;

/// <summary>
/// Slice 6: finished demo stays, with no account, and a review for most of them, so the review screens show something.
/// Runs only when <c>Seed__Demo=true</c> and <c>demo-seed</c> is recorded, and touches only the rooms of the demo hotels
/// that step made. A demo booking has an address ending in <see cref="DemoEmailDomain"/>; a room that already has one is
/// skipped, so nothing is added twice. The stays carry no payment, because none was made.
/// </summary>
internal sealed class DemoReviewsStep(IConfiguration configuration, TimeProvider time) : IUpgradeStep
{
    public const string DemoEmailDomain = "@demo.invalid";

    private sealed record DemoReview(string Hotel, string Room, int DaysAgo, int Nights, string Guest, int? Stars, string? Text);

    // The Desert Rose "Cactus Single" has no review, so "no reviews" is also shown.
    private static readonly DemoReview[] Reviews =
    [
        new("Harbour Lights Hotel", "Harbour Suite", 40, 3, "Maya", 5, "Lovely view of the water and a very comfortable bed."),
        new("Harbour Lights Hotel", "Harbour Suite", 20, 2, "Tom", 4, "Great suite. Breakfast was good, the lift was slow."),
        new("Harbour Lights Hotel", "Garden Double", 30, 2, "Elena", 4, "Quiet room, friendly staff."),
        new("Desert Rose Resort", "Dune Deluxe", 25, 4, "Sam", 5, "The terrace at sunset was the best part of the trip."),
        new("Desert Rose Resort", "Dune Deluxe", 10, 2, "Priya", 3, "Nice room, but the pool was busy."),
        new("Desert Rose Resort", "Cactus Single", 15, 1, "Noah", null, null),
    ];

    public string Name => "demo-reviews";

    public async Task<string?> RunAsync(CoreDbContext db, CancellationToken cancellationToken)
    {
        if (!bool.TryParse(configuration[DemoSeedStep.EnabledKey], out var enabled) || !enabled)
            return null;
        if (!await db.UpgradeRuns.AnyAsync(run => run.Step == "demo-seed", cancellationToken))
            return null;

        var rooms = await db.HotelRooms
            .Where(room => !room.IsDeleted)
            .Select(room => new { room.Id, room.NormalizedName, Hotel = room.Hotel!.NormalizedName, room.RegularRate, room.Hotel!.TaxPercent, room.Hotel.CancellationWindowDays })
            .ToListAsync(cancellationToken);
        var withDemo = (await db.Bookings
            .Where(booking => booking.GuestEmail != null && booking.GuestEmail.EndsWith(DemoEmailDomain))
            .Select(booking => booking.RoomId).Distinct().ToListAsync(cancellationToken)).ToHashSet();

        var now = time.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);
        var bookings = 0;
        var reviews = 0;
        foreach (var demo in Reviews)
        {
            var room = rooms.SingleOrDefault(r =>
                r.Hotel == demo.Hotel.ToUpperInvariant() && r.NormalizedName == demo.Room.ToUpperInvariant());
            if (room is null || withDemo.Contains(room.Id))
                continue;

            var checkOut = today.AddDays(-demo.DaysAgo);
            var subtotal = room.RegularRate * demo.Nights;
            var tax = Math.Round(subtotal * room.TaxPercent / 100m, 2, MidpointRounding.AwayFromZero);
            var booking = new Booking
            {
                RoomId = room.Id,
                GuestName = demo.Guest,
                GuestEmail = demo.Guest.ToLowerInvariant() + DemoEmailDomain,
                CheckIn = checkOut.AddDays(-demo.Nights),
                CheckOut = checkOut,
                Guests = 1,
                NightlyRate = room.RegularRate,
                TaxPercent = room.TaxPercent,
                Subtotal = subtotal,
                Tax = tax,
                Total = subtotal + tax,
                CancellationWindowDays = room.CancellationWindowDays,
                Status = BookingStatus.CheckedOut,
                PaymentSettledUtc = now,
                CreatedUtc = now,
            };
            booking.StatusChanges.Add(new BookingStatusChange
            {
                Status = BookingStatus.CheckedOut, AtUtc = now, ActorName = BookingStatusChange.SystemActor,
            });
            db.Bookings.Add(booking);
            bookings++;
            if (demo.Stars is { } stars && demo.Text is { } text)
            {
                db.Reviews.Add(new Review
                {
                    Booking = booking, RoomId = room.Id, Stars = stars, Text = text, FirstName = demo.Guest,
                    CreatedUtc = checkOut.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddDays(1),
                });
                reviews++;
            }
        }

        if (bookings == 0)
            return "";

        await db.SaveChangesAsync(cancellationToken);
        return new StringBuilder("Demo reviews added: ").Append(bookings).Append(" finished stays, ").Append(reviews)
            .Append(" reviews.\n").ToString();
    }
}
