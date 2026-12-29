using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Bookings;

/// <summary>
/// The one way the lifecycle use cases change a booking: load it, compare the version the person saw, ask
/// <see cref="BookingRules"/> whether the action is allowed, let it make the change, save. Two people acting at once
/// both load the same row version, so exactly one save succeeds and the other is told the status changed (S2-04).
/// The status itself is only ever set by <see cref="BookingRules"/>.
/// </summary>
internal static class BookingChange
{
    public static async Task RunAsync(IDbContextFactory<CoreDbContext> contexts, TimeProvider time, int bookingId,
        string? ownerUserId, string? version, Func<Booking, DateOnly, ActionState> check,
        Action<CoreDbContext, Booking, DateTime> apply, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var row = await db.Bookings
            .Where(b => b.Id == bookingId && (ownerUserId == null || b.UserId == ownerUserId))
            .Select(b => new { Booking = b, Zone = b.Room!.Hotel!.TimeZoneId })
            .SingleOrDefaultAsync(ct)
            ?? throw new AppException(ErrorCodes.NotFound, "Booking not found.");
        var booking = row.Booking;

        if (version is not null)
        {
            var seen = RowVersions.Decode(version);
            if (!seen.AsSpan().SequenceEqual(booking.RowVersion))
                throw Changed(booking.Status);
            db.Entry(booking).Property(b => b.RowVersion).OriginalValue = seen;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var allowed = check(booking, HotelClock.Today(row.Zone, new DateTimeOffset(now, TimeSpan.Zero)));
        if (!allowed.Allowed)
            throw new AppException(ErrorCodes.NotAllowed, allowed.BlockedReason!) { CurrentStatus = booking.Status.ToContract() };

        apply(db, booking, now);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException e)
        {
            var current = await db.Bookings.AsNoTracking().Where(b => b.Id == bookingId).Select(b => (BookingStatus?)b.Status)
                .SingleOrDefaultAsync(ct);
            throw current is { } status
                ? new AppException(ErrorCodes.StatusChanged, ChangedText(status), e) { CurrentStatus = status.ToContract() }
                : new AppException(ErrorCodes.NotFound, "Booking not found.", e);
        }
    }

    private static AppException Changed(BookingStatus status) =>
        new(ErrorCodes.StatusChanged, ChangedText(status)) { CurrentStatus = status.ToContract() };

    private static string ChangedText(BookingStatus status) => $"This booking changed. It is now {status}.";
}
