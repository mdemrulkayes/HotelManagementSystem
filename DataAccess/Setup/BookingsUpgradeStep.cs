using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace DataAccess.Setup;

/// <summary>
/// Slice 4 (DM-1 to DM-4): the <c>Bookings</c> migration renamed the old orders and left every one with
/// <see cref="BookingStatus.Unmapped"/>. This step gives each its real status, using the hotel's own "today" because
/// the time zone is the hotel's (architecture 3.4):
/// paid with check-out on or before today becomes CheckedOut, other paid becomes Confirmed, unpaid becomes Expired.
/// "Paid" is the old flag. Each change writes a <see cref="BookingStatusChange"/> by "System".
/// It then marks for review, with a note, every migrated Confirmed booking that overlaps another blocking booking,
/// every row whose check-out is not after check-in, and every negative total. Nothing else is changed: no date,
/// amount or guest detail. The report lists what an owner has to look at.
/// </summary>
internal sealed class BookingsUpgradeStep(TimeProvider time) : IUpgradeStep
{
    // Markers the Bookings migration wrote into ReviewNote for what its type changes could not keep.
    private const string TimeMarker = "[time] ";
    private const string SessionMarker = "[session] ";

    public string Name => "bookings";

    public async Task<string?> RunAsync(CoreDbContext db, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var legacy = await db.Bookings.Where(b => b.Status == BookingStatus.Unmapped)
            .OrderBy(b => b.Id).ToListAsync(cancellationToken);
        if (legacy.Count == 0)
            return "Nothing needed attention.";

        var roomIds = legacy.Select(b => b.RoomId).Distinct().ToList();
        var zones = await db.HotelRooms.AsNoTracking().Where(r => roomIds.Contains(r.Id))
            .Select(r => new { r.Id, r.HotelId, r.Hotel!.TimeZoneId })
            .ToDictionaryAsync(r => r.Id, cancellationToken);
        var unknownZones = new SortedSet<string>(StringComparer.Ordinal);
        var todays = new Dictionary<string, DateOnly>(StringComparer.Ordinal);

        DateOnly Today(int roomId)
        {
            var id = zones[roomId].TimeZoneId;
            if (todays.TryGetValue(id, out var known))
                return known;
            TimeZoneInfo zone;
            try
            {
                zone = TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                unknownZones.Add(id);
                zone = TimeZoneInfo.Utc;
            }

            return todays[id] = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        }

        // What the migration staged in ReviewNote, kept for the report before the notes are replaced.
        var staged = legacy.ToDictionary(b => b.Id, b => b.ReviewNote);

        // 1. Status.
        var counts = new SortedDictionary<BookingStatus, int>();
        foreach (var booking in legacy)
        {
            booking.Status = booking.LegacyIsPaid == true
                ? booking.CheckOut <= Today(booking.RoomId) ? BookingStatus.CheckedOut : BookingStatus.Confirmed
                : BookingStatus.Expired;
            counts[booking.Status] = counts.GetValueOrDefault(booking.Status) + 1;
            db.BookingStatusChanges.Add(new BookingStatusChange
            {
                Booking = booking,
                Status = booking.Status,
                AtUtc = now.UtcDateTime,
                ActorName = BookingStatusChange.SystemActor,
            });
        }

        // 2. Conflicts: blocking bookings are Confirmed and CheckedIn; a row with no nights blocks nothing.
        var blocking = await db.Bookings.AsNoTracking()
            .Where(b => b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.CheckedIn)
            .Where(b => b.CheckOut > b.CheckIn)
            .Select(b => new { b.Id, b.RoomId, b.CheckIn, b.CheckOut })
            .ToListAsync(cancellationToken);
        // The rows just mapped are tracked, so the database does not show their new status yet.
        var mappedBlocking = legacy.Where(b => b.Status == BookingStatus.Confirmed && b.CheckOut > b.CheckIn)
            .Select(b => new { b.Id, b.RoomId, b.CheckIn, b.CheckOut });
        var migratedIds = legacy.Select(b => b.Id).ToHashSet();
        var all = blocking.Where(b => !migratedIds.Contains(b.Id)).Concat(mappedBlocking)
            .ToLookup(b => b.RoomId);

        var overlaps = new List<string>();
        var invalid = new List<string>();
        var negative = new List<string>();
        foreach (var booking in legacy)
        {
            var reasons = new List<string>();
            if (booking.Status == BookingStatus.Confirmed && booking.CheckOut > booking.CheckIn)
            {
                var others = all[booking.RoomId]
                    .Where(o => o.Id != booking.Id && booking.CheckIn < o.CheckOut && o.CheckIn < booking.CheckOut)
                    .Select(o => o.Id).Order().ToList();
                if (others.Count > 0)
                {
                    var names = string.Join(", ", others.Take(5).Select(Reference))
                        + (others.Count > 5 ? $" and {others.Count - 5} more" : "");
                    reasons.Add($"Overlaps {names}.");
                    overlaps.Add($"{Reference(booking.Id)} (room {booking.RoomId}, {booking.CheckIn:yyyy-MM-dd} to "
                        + $"{booking.CheckOut:yyyy-MM-dd}) overlaps {names}");
                }
            }

            if (booking.CheckOut <= booking.CheckIn)
            {
                reasons.Add("Check-out is not after check-in.");
                invalid.Add($"{Reference(booking.Id)} (room {booking.RoomId}): check-in {booking.CheckIn:yyyy-MM-dd}, "
                    + $"check-out {booking.CheckOut:yyyy-MM-dd}");
            }

            if (booking.Total < 0)
            {
                reasons.Add("Negative total.");
                negative.Add($"{Reference(booking.Id)} (room {booking.RoomId}): {booking.Total:0.00}");
            }

            // The migration's staging note is read below and then replaced.
            var old = Strip(staged[booking.Id]);
            if (reasons.Count > 0)
            {
                booking.NeedsReview = true;
                booking.ReviewNote = Cut(string.Join(' ', reasons) + (old.Length > 0 ? " " + old : ""));
            }
            else
            {
                booking.ReviewNote = null;
            }
        }

        // 3. The report.
        var text = new StringBuilder();
        text.Append("Old orders mapped to bookings: ")
            .Append(string.Join(", ", counts.Select(c => $"{c.Value} {c.Key}")))
            .Append(".\n\n");
        if (unknownZones.Count > 0)
            text.Append("Time zones not known on this machine, so UTC was used for today's date: ")
                .Append(string.Join(", ", unknownZones.Select(ReportText.Short))).Append(".\n\n");

        ReportText.AppendList(text,
            "Confirmed bookings that overlap another booking; marked for review, nothing was changed", overlaps);
        ReportText.AppendList(text,
            "Orders whose check-out is not after check-in; marked for review, nothing was changed", invalid);
        ReportText.AppendList(text,
            "Orders with a negative total; marked for review, the amount was kept", negative);
        ReportText.AppendList(text, "Orders whose user matches no account; the original value is kept in LegacyUserId",
            legacy.Where(b => b.UserId is null)
                .Select(b => $"{Reference(b.Id)}: user '{ReportText.Short(b.LegacyUserId ?? "")}'").ToList());
        ReportText.AppendList(text,
            "Unpaid orders with a Stripe session, now Expired. The workers do not poll them: check each in the Stripe "
            + "console in case the guest paid",
            legacy.Where(b => b.LegacyIsPaid != true && !string.IsNullOrWhiteSpace(b.StripeSessionId))
                .Select(b => $"{Reference(b.Id)}: session {ReportText.Short(b.StripeSessionId!)}").ToList());
        ReportText.AppendList(text,
            "Orders that used a Stripe session another order also used",
            legacy.Where(b => !string.IsNullOrWhiteSpace(b.StripeSessionId))
                .GroupBy(b => b.StripeSessionId!, StringComparer.Ordinal)
                .Where(g => g.Count() > 1)
                .OrderBy(g => g.Min(b => b.Id))
                .Select(g => $"session {ReportText.Short(g.Key)}: {string.Join(", ", g.Select(b => Reference(b.Id)))}")
                .ToList());
        ReportText.AppendList(text,
            "Orders whose dates were not at midnight UTC; only the date is kept (the old values are in the note)",
            StagedWith(staged, TimeMarker));
        ReportText.AppendList(text,
            "Orders whose Stripe session id was longer than 255 characters, so it was removed",
            StagedWith(staged, SessionMarker));

        return text.ToString();
    }

    private static string Reference(int id) => $"HB-{id:D6}";

    private static string Cut(string value) => value.Length <= Booking.ReviewNoteMaxLength
        ? value
        : value[..(Booking.ReviewNoteMaxLength - 3)] + "...";

    private static string Strip(string? note) =>
        (note ?? "").Replace(TimeMarker, "", StringComparison.Ordinal)
            .Replace(SessionMarker, "", StringComparison.Ordinal).Trim();

    private static List<string> StagedWith(Dictionary<int, string?> staged, string marker) => staged
        .Where(b => b.Value is not null && b.Value.Contains(marker, StringComparison.Ordinal))
        .OrderBy(b => b.Key)
        .Select(b => $"{Reference(b.Key)}: {ReportText.Short(Strip(b.Value))}")
        .ToList();
}
