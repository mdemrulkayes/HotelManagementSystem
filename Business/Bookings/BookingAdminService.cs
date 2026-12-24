using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Contract = Common.Contracts.Bookings;

namespace Business.Bookings;

/// <summary>
/// Bookings for the admin site: lists and reads, and passes its four actions to the use cases (architecture 2.2). Every
/// method needs the Admin role; a Developer has no access to bookings (requirements section 4).
/// </summary>
public sealed class BookingAdminService(IDbContextFactory<CoreDbContext> contexts, TimeProvider time, CheckInBooking checkIn,
    CheckOutBooking checkOut, CancelBooking cancel, RetryRefund retry) : IBookingAdminService
{
    public const int PageSize = 25;

    public async Task<PagedResult<BookingRow>> ListAsync(Actor a, BookingListQuery q, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin);
        if (q.Page < 1)
            throw FieldErrors.One("page", "The page must be 1 or more.");

        var now = time.GetUtcNow().UtcDateTime;
        await using var db = await contexts.CreateDbContextAsync(ct);
        var bookings = db.Bookings.AsNoTracking().AsQueryable();
        if (q.HotelId is { } hotelId)
            bookings = bookings.Where(b => b.Room!.HotelId == hotelId);
        if (q.EmailFailedOnly)
            bookings = bookings.Where(b => db.EmailMessages.Any(e => e.BookingId == b.Id && e.Status == EmailStatus.Failed));
        if (q.NeedsReviewOnly)
            bookings = bookings.Where(b => b.NeedsReview);
        if (q.Status is { } status)
            bookings = status switch
            {
                // As shown to people: a Pending booking whose hold has lapsed is Expired.
                Contract.BookingStatus.Pending => bookings.Where(b => b.Status == BookingStatus.Pending && b.HoldExpiresUtc > now),
                Contract.BookingStatus.Expired => bookings.Where(b => b.Status == BookingStatus.Expired
                    || b.Status == BookingStatus.Unmapped
                    || (b.Status == BookingStatus.Pending && (b.HoldExpiresUtc == null || b.HoldExpiresUtc <= now))),
                _ => bookings.Where(b => b.Status == Stored(status)),
            };

        var total = await bookings.CountAsync(ct);
        var page = await bookings.OrderByDescending(b => b.Id).Skip(Paging.Skip(q.Page, PageSize)).Take(PageSize)
            .Select(b => new
            {
                b.Id, b.GuestName, HotelName = b.Room!.Hotel!.Name, RoomName = b.Room.Name, b.CheckIn, b.CheckOut,
                b.Subtotal, b.Tax, b.Total, b.Status, b.HoldExpiresUtc, b.RefundState, b.NeedsReview, b.ReviewNote,
            }).ToListAsync(ct);

        var items = page.Select(b => new BookingRow(b.Id, BookingRules.Reference(b.Id), b.GuestName, b.HotelName, b.RoomName,
            b.CheckIn, b.CheckOut, b.Subtotal, b.Tax, b.Total, Shown(b.Status, b.HoldExpiresUtc, now),
            b.RefundState.ToContract(), b.NeedsReview, b.ReviewNote)).ToList();
        return new PagedResult<BookingRow>(items, q.Page, PageSize, total);
    }

    public Task<BookingDetail> GetAsync(Actor a, int id, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin);
        return ReadAsync(id, ct);
    }

    public async Task<BookingDetail> CheckInAsync(Actor a, int id, string version, CancellationToken ct)
    {
        await checkIn.HandleAsync(a, id, version, ct);
        return await ReadAsync(id, ct);
    }

    public async Task<BookingDetail> CheckOutAsync(Actor a, int id, string version, CancellationToken ct)
    {
        await checkOut.HandleAsync(a, id, version, ct);
        return await ReadAsync(id, ct);
    }

    public async Task<BookingDetail> CancelAsync(Actor a, int id, string version, CancellationToken ct)
    {
        await cancel.HandleAsync(a, id, CancelRule.Admin, version, ct);
        return await ReadAsync(id, ct);
    }

    public async Task<BookingDetail> RetryRefundAsync(Actor a, int id, string version, CancellationToken ct)
    {
        await retry.HandleAsync(a, id, version, ct);
        return await ReadAsync(id, ct);
    }

    private async Task<BookingDetail> ReadAsync(int id, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var row = await db.Bookings.AsNoTracking().Where(b => b.Id == id).Select(b => new
        {
            Booking = b, HotelName = b.Room!.Hotel!.Name, RoomName = b.Room.Name, b.Room.Hotel.TimeZoneId,
            Phone = db.Users.Where(u => u.Id == b.UserId).Select(u => u.PhoneNumber).FirstOrDefault(),
            History = b.StatusChanges.OrderBy(c => c.AtUtc).ThenBy(c => c.Id).ToList(),
        }).SingleOrDefaultAsync(ct) ?? throw new AppException(ErrorCodes.NotFound, "Booking not found.");

        var b = row.Booking;
        var now = time.GetUtcNow();
        var today = HotelClock.Today(row.TimeZoneId, now);
        var actions = BookingRules.Actions(b, today, CancelRule.Admin);
        var summary = new BookingRow(b.Id, BookingRules.Reference(b.Id), b.GuestName, row.HotelName, row.RoomName, b.CheckIn,
            b.CheckOut, b.Subtotal, b.Tax, b.Total, Shown(b.Status, b.HoldExpiresUtc, now.UtcDateTime),
            b.RefundState.ToContract(), b.NeedsReview, b.ReviewNote);
        var history = row.History.Select(c => new BookingEvent(c.Status?.ToContract(), c.RefundState?.ToContract(),
            DateTime.SpecifyKind(c.AtUtc, DateTimeKind.Utc), c.ActorName)).ToList();

        var emails = await db.EmailMessages.AsNoTracking().Where(e => e.BookingId == id)
            .Select(e => new { e.Kind, e.Status }).ToListAsync(ct);
        EmailOutcome Outcome(EmailKind kind) => emails.FirstOrDefault(e => e.Kind == kind) is { } mail
            ? mail.Status switch
            {
                EmailStatus.Sent => EmailOutcome.Sent,
                EmailStatus.Failed => EmailOutcome.Failed,
                EmailStatus.Off => EmailOutcome.Off,
                _ => EmailOutcome.Pending,
            }
            : EmailOutcome.NotDue;

        return new BookingDetail(summary, b.GuestEmail, row.Phone, b.Guests, b.NightlyRate, b.TaxPercent,
            b.CancellationWindowDays, today, b.RefundFailureReason, PaymentReference(b), b.RefundId,
            Outcome(EmailKind.Confirmation), Outcome(EmailKind.Cancellation), history, actions.CheckIn, actions.CheckOut, actions.Cancel,
            actions.RetryRefund, RowVersions.Encode(b.RowVersion));
    }

    private static string? PaymentReference(Booking b) => !BookingRules.IsPaid(b)
        ? null
        : b.PaymentIntentId ?? b.StripeSessionId ?? "Migrated booking, no payment reference recorded";

    private static Contract.BookingStatus Shown(BookingStatus status, DateTime? holdExpiresUtc, DateTime now) =>
        status == BookingStatus.Pending && !(holdExpiresUtc > now) ? Contract.BookingStatus.Expired : status.ToContract();

    private static BookingStatus Stored(Contract.BookingStatus status) => status switch
    {
        Contract.BookingStatus.Confirmed => BookingStatus.Confirmed,
        Contract.BookingStatus.CheckedIn => BookingStatus.CheckedIn,
        Contract.BookingStatus.CheckedOut => BookingStatus.CheckedOut,
        Contract.BookingStatus.Cancelled => BookingStatus.Cancelled,
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };
}
