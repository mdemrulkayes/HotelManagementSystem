using System;
using System.Threading;
using System.Threading.Tasks;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Shared.Emails;

/// <summary>
/// The only code that writes an outbox row (architecture 6.7). The row is added to the caller's context, so it commits
/// or rolls back with the booking change; nothing here saves. The API's email worker sends it later.
/// </summary>
public static class EmailOutbox
{
    /// <summary>
    /// Adds a Pending row for a booking that has none of this kind. Use it where the same change can be reached again,
    /// such as a repeated payment notice: the unique index on (booking, kind) is only the last barrier, and a violation
    /// would abort the caller's whole transaction.
    /// </summary>
    public static async Task QueueOnceAsync(CoreDbContext db, Booking booking, EmailKind kind, DateTime nowUtc, CancellationToken ct)
    {
        if (booking.Id != 0 && await db.EmailMessages.AnyAsync(e => e.BookingId == booking.Id && e.Kind == kind, ct))
            return;
        Queue(db, booking, kind, nowUtc);
    }

    /// <summary>Adds a Pending row without looking. For a change that happens once, such as the move to Cancelled.</summary>
    public static void Queue(CoreDbContext db, Booking booking, EmailKind kind, DateTime nowUtc) =>
        db.EmailMessages.Add(new EmailMessage
        {
            Booking = booking, Kind = kind, Status = EmailStatus.Pending, NextTryUtc = nowUtc, CreatedUtc = nowUtc,
        });
}
