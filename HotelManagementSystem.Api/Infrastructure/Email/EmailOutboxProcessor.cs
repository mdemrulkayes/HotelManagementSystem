#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared.Emails;
using Business.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace HotelManagementSystem.Api.Infrastructure.Email;

/// <summary>
/// Sends the rows of the email outbox (architecture 6.7), one batch per call. A row is claimed with a conditional update
/// (Pending to Sending) before the send, so two workers never send the same row, and marked Sent after it. A row left in
/// Sending by a crash becomes Failed with "outcome unknown" and is never sent again: a duplicate is worse than a gap that
/// an Admin can see (EM-01). One bad message never stops the others. Nothing here logs an address, a body or a password.
/// </summary>
public sealed class EmailOutboxProcessor(IDbContextFactory<CoreDbContext> contexts, IEmailSender sender, TimeProvider time,
    ILogger<EmailOutboxProcessor> logger)
{
    public const int BatchSize = 20;
    public const int MaxTries = 5;

    /// <summary>How long a row may stay in Sending before it counts as lost. A send ends within 10 seconds.</summary>
    public static readonly TimeSpan SendLease = TimeSpan.FromMinutes(2);

    /// <summary>Waits after the first, second, third and fourth failed try.</summary>
    public static readonly TimeSpan[] Backoff = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2)];

    public const string UnknownOutcome = "Outcome unknown: the application stopped while sending. The message is not sent again.";
    public const string NoAddress = "The booking has no email address.";
    public const string BadAddress = "The booking's email address is not valid.";

    private static readonly EventId Sent = new(6101, nameof(Sent));
    private static readonly EventId Retry = new(6102, nameof(Retry));
    private static readonly EventId GaveUp = new(6103, nameof(GaveUp));
    private static readonly EventId SwitchedOff = new(6104, nameof(SwitchedOff));
    private static readonly EventId Lost = new(6105, nameof(Lost));
    private static readonly EventId Broken = new(6106, nameof(Broken));

    private sealed record Row(int BookingId, EmailKind Kind, int Tries, string? To, EmailFacts Facts);

    /// <summary>Handles what is due. Returns how many messages were sent. <paramref name="stop"/> is checked between messages only.</summary>
    public async Task<int> RunOnceAsync(CancellationToken stop)
    {
        await using var db = await contexts.CreateDbContextAsync(stop);
        var now = Now();

        var cutoff = now - SendLease;
        var lost = await db.EmailMessages
            .Where(e => e.Status == EmailStatus.Sending && (e.NextTryUtc == null || e.NextTryUtc < cutoff))
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, EmailStatus.Failed).SetProperty(e => e.NextTryUtc, (DateTime?)null)
                .SetProperty(e => e.LastError, UnknownOutcome), stop);
        if (lost > 0)
            logger.LogWarning(Lost, "{Count} email messages were left sending by a stop and are marked failed, not resent", lost);

        if (!sender.IsEnabled)
        {
            var off = await db.EmailMessages.Where(e => e.Status == EmailStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, EmailStatus.Off).SetProperty(e => e.NextTryUtc, (DateTime?)null)
                    .SetProperty(e => e.LastError, (string?)null), stop);
            if (off > 0)
                logger.LogWarning(SwitchedOff, "Email is off: {Count} messages were marked off and will not be sent later", off);
            return 0;
        }

        var due = await db.EmailMessages.Where(e => e.Status == EmailStatus.Pending && e.NextTryUtc <= now)
            .OrderBy(e => e.NextTryUtc).ThenBy(e => e.Id).Select(e => e.Id).Take(BatchSize).ToListAsync(stop);

        var sent = 0;
        foreach (var id in due)
        {
            if (stop.IsCancellationRequested) break;
            try
            {
                if (await HandleAsync(db, id)) sent++;
            }
            catch (Exception e)
            {
                // The type only: the text of a database or mail error may hold an address.
                logger.LogError(Broken, "Email message {EmailId} could not be handled ({Reason})", id, e.GetType().Name);
            }
        }

        return sent;
    }

    private DateTime Now() => time.GetUtcNow().UtcDateTime;

    private async Task<bool> HandleAsync(CoreDbContext db, int id)
    {
        // The claim: only one worker changes this row from Pending, and it alone sends.
        var claimedAt = Now();
        var claimed = await db.EmailMessages.Where(e => e.Id == id && e.Status == EmailStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, EmailStatus.Sending).SetProperty(e => e.NextTryUtc, claimedAt));
        if (claimed == 0) return false;

        Row row;
        try
        {
            row = await ReadAsync(db, id);
        }
        catch
        {
            // Nothing was sent: give the row back so the next batch takes it.
            await FinishAsync(db, id, EmailStatus.Pending, tries: null, Now() + Backoff[0], null, sent: false);
            throw;
        }

        if (string.IsNullOrWhiteSpace(row.To))
            return await FailAsync(db, id, row, NoAddress);
        if (!IsPlainAddress(row.To))
            return await FailAsync(db, id, row, BadAddress);

        var content = row.Kind == EmailKind.Confirmation ? EmailTexts.Confirmation(row.Facts) : EmailTexts.Cancellation(row.Facts);
        try
        {
            // The send ends by its own limit; a stop waits for it rather than leaving the outcome unknown.
            await sender.SendAsync(new EmailMessage(row.To.Trim(), content.Subject, content.Html, content.Text), CancellationToken.None);
        }
        catch (EmailDeliveryException e)
        {
            var tries = row.Tries + 1;
            if (e.Permanent || tries >= MaxTries)
            {
                await FinishAsync(db, id, EmailStatus.Failed, tries, null, e.Message, sent: false);
                logger.LogError(GaveUp, "Email {Kind} of booking {BookingId} failed for good after {Tries} tries ({Reason})",
                    row.Kind, row.BookingId, tries, e.Message);
            }
            else
            {
                await FinishAsync(db, id, EmailStatus.Pending, tries, Now() + Backoff[tries - 1], e.Message, sent: false);
                logger.LogWarning(Retry, "Email {Kind} of booking {BookingId} failed on try {Tries} and will be tried again ({Reason})",
                    row.Kind, row.BookingId, tries, e.Message);
            }

            return false;
        }

        // A sender that is switched off in the meantime sends nothing and says so.
        await FinishAsync(db, id, EmailStatus.Sent, null, null, null, sent: true);
        logger.LogInformation(Sent, "Email {Kind} of booking {BookingId} was sent", row.Kind, row.BookingId);
        return true;
    }

    private async Task<bool> FailAsync(CoreDbContext db, int id, Row row, string reason)
    {
        await FinishAsync(db, id, EmailStatus.Failed, row.Tries, null, reason, sent: false);
        logger.LogWarning(GaveUp, "Email {Kind} of booking {BookingId} cannot be sent ({Reason})", row.Kind, row.BookingId, reason);
        return false;
    }

    /// <summary>Ends a claim. Only a row still Sending changes, so a row that recovery already failed is not overwritten.</summary>
    private async Task FinishAsync(CoreDbContext db, int id, EmailStatus status, int? tries, DateTime? next, string? error, bool sent)
    {
        var at = Now();
        var text = error is not null && error.Length > DataAccess.Data.EmailMessage.LastErrorMaxLength
            ? error[..DataAccess.Data.EmailMessage.LastErrorMaxLength] : error;
        await db.EmailMessages.Where(e => e.Id == id && e.Status == EmailStatus.Sending)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, status).SetProperty(e => e.NextTryUtc, next)
                .SetProperty(e => e.LastError, text).SetProperty(e => e.SentUtc, sent ? at : (DateTime?)null)
                .SetProperty(e => e.Tries, e => tries ?? e.Tries));
    }

    private static async Task<Row> ReadAsync(CoreDbContext db, int id)
    {
        var r = await db.EmailMessages.AsNoTracking().Where(e => e.Id == id).Select(e => new
        {
            e.BookingId, e.Kind, e.Tries, To = e.Booking!.GuestEmail, e.Booking!.GuestName, RoomName = e.Booking!.Room!.Name,
            HotelName = e.Booking!.Room!.Hotel!.Name, e.Booking!.CheckIn, e.Booking!.CheckOut, e.Booking!.Guests, e.Booking!.Subtotal,
            e.Booking!.TaxPercent, e.Booking!.Tax, e.Booking!.Total, e.Booking!.RefundState,
        }).SingleAsync();
        return new Row(r.BookingId, r.Kind, r.Tries, r.To, new EmailFacts(BookingRules.Reference(r.BookingId), r.GuestName,
            r.HotelName, r.RoomName, r.CheckIn, r.CheckOut, r.Guests, r.Subtotal, r.TaxPercent, r.Tax, r.Total,
            r.RefundState != RefundState.None));
    }

    /// <summary>One bare address: no name part, no second address and no control character that could start a header line.</summary>
    internal static bool IsPlainAddress(string value)
    {
        var text = value.Trim();
        if (text.Any(char.IsControl) || text.Length > 254) return false;
        return MailboxAddress.TryParse(text, out var address) && string.IsNullOrEmpty(address.Name) && address.Address == text
            && !text.Contains(',') && !text.Contains(';');
    }
}
