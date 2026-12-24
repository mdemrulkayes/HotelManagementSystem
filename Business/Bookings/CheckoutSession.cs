using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Payments;
using Business.Shared;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BookingStatus = DataAccess.Data.BookingStatus;

namespace Business.Bookings;

/// <summary>
/// The part of checkout after the hold exists (architecture 6.3 steps 3 and 4): creates the payment session outside
/// any transaction, stores its id and address, and handles every way that can end. The payment address is given out
/// only after the session id is stored, so a session that was never stored cannot be paid. Helper of
/// <see cref="CreateBooking"/>.
/// <para>
/// Without a registered <see cref="IPaymentGateway"/> every checkout ends as the provider's definite refusal.
/// </para>
/// </summary>
public sealed class CheckoutSession(
    IDbContextFactory<CoreDbContext> contexts,
    RoomLock rooms,
    TimeProvider time,
    ILogger<CheckoutSession> logger,
    IPaymentGateway? gateway = null)
{
    /// <summary>How long a request waits for an identical one that is still creating the session.</summary>
    public static readonly TimeSpan KeyInUseWait = TimeSpan.FromSeconds(10);

    /// <summary>How often it looks at the booking while waiting.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(200);

    private const string UnavailableText = "Payment is not available right now. Please try again later.";
    private const string GoneText = "This room is no longer held for you. Please choose your dates again.";

    private sealed record Stored(int Id, int RoomId, BookingStatus Status, DateTime? HoldExpiresUtc, string? SessionId,
        string? Url, decimal Total, DateOnly CheckIn, DateOnly CheckOut, string RoomName, string HotelName,
        int? Guests)
    {
        public bool IsLive(DateTime now) => Status == BookingStatus.Pending && HoldExpiresUtc > now;
    }

    /// <summary>The checkout of a booking this request holds (new, or the caller's own resumed one).</summary>
    public async Task<CheckoutResult> OpenAsync(int bookingId, bool resumed, CancellationToken ct)
    {
        var stored = await ReadAsync(bookingId, ct);
        var now = time.GetUtcNow().UtcDateTime;
        if (!stored.IsLive(now))
            throw new AppException(ErrorCodes.RoomUnavailable, GoneText);
        if (stored.SessionId is not null && stored.Url is not null)
            return ResultOf(stored, resumed);

        if (gateway is null)
        {
            logger.LogWarning("Checkout of booking {BookingId} refused: no payment gateway is configured", bookingId);
            return await ReleaseAsync(stored, resumed, settle: true, ct);
        }

        var request = Describe(stored);
        var started = time.GetTimestamp();
        var outcome = await CreateAsync(gateway, request, ct);
        while (outcome.Kind == SessionCreationKind.KeyInUse)
        {
            // Another identical request is creating the session. Change nothing; look for what it stored.
            if (time.GetElapsedTime(started) >= KeyInUseWait)
            {
                logger.LogWarning("Checkout of booking {BookingId}: the session is still being created by another request", bookingId);
                throw new AppException(ErrorCodes.PaymentUnavailable, UnavailableText);
            }

            await Task.Delay(PollInterval, time, ct);
            stored = await ReadAsync(bookingId, ct);
            if (!stored.IsLive(time.GetUtcNow().UtcDateTime))
                throw new AppException(ErrorCodes.PaymentUnavailable, UnavailableText);
            if (stored.SessionId is not null && stored.Url is not null)
                return ResultOf(stored, resumed);
            outcome = await CreateAsync(gateway, request, ct);
        }

        return outcome.Kind switch
        {
            SessionCreationKind.Created => await StoreAsync(stored, outcome, resumed, gateway, ct),
            // A definite refusal: nothing was created, so the hold may go and the booking is settled.
            SessionCreationKind.Refused => await ReleaseAsync(stored, resumed, settle: true, ct, outcome.Detail),
            // Unknown: a session may exist. The hold goes, but never settled; the worker looks again later.
            _ => await ReleaseAsync(stored, resumed, settle: false, ct, outcome.Detail),
        };
    }

    private async Task<SessionCreation> CreateAsync(IPaymentGateway payments, CheckoutSessionRequest request,
        CancellationToken ct)
    {
        try
        {
            return await payments.CreateSessionAsync(request, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            // A gateway that fails by exception has told us nothing: the outcome is unknown.
            logger.LogError(e, "Creating the payment session of booking {BookingId} failed unexpectedly", request.BookingId);
            return SessionCreation.Unknown(e.GetType().Name);
        }
    }

    private async Task<CheckoutResult> StoreAsync(Stored held, SessionCreation created, bool resumed,
        IPaymentGateway payments, CancellationToken ct)
    {
        var sessionId = created.SessionId!;
        var url = created.Url!;
        if (sessionId.Length > Booking.SessionIdMaxLength)
            throw new AppException(ErrorCodes.PaymentUnavailable, UnavailableText);

        // Under the lock, with the row version: a lost race reloads and decides again (architecture 6.3 table).
        var saved = await rooms.RunAsync<(Stored? Stored, bool Foreign)>(held.RoomId, async (locked, token) =>
        {
            var booking = await locked.Db.Bookings.SingleAsync(b => b.Id == held.Id, token);
            if (!BookingRules.IsHoldLive(booking, locked.NowUtc))
                return (null, false);
            if (booking.StripeSessionId is null)
            {
                booking.StripeSessionId = sessionId;
                booking.CheckoutUrl = url;
                await locked.Db.SaveChangesAsync(token);
            }

            var foreign = booking.StripeSessionId != sessionId;
            return (held with { SessionId = booking.StripeSessionId, Url = booking.CheckoutUrl, HoldExpiresUtc = booking.HoldExpiresUtc }, foreign);
        }, ct);

        if (saved.Stored is null)
        {
            // The booking is no longer Pending with a live hold: this session must not stay payable.
            await ExpireQuietlyAsync(payments, sessionId, held.Id);
            throw new AppException(ErrorCodes.RoomUnavailable, GoneText);
        }

        if (saved.Foreign)
        {
            // Another session was stored first (it cannot happen with one idempotency key, but money is at stake).
            logger.LogWarning("Booking {BookingId} already has another payment session; expiring the new one", held.Id);
            await ExpireQuietlyAsync(payments, sessionId, held.Id);
        }

        return ResultOf(saved.Stored, resumed);
    }

    /// <summary>
    /// Refusal or unknown outcome. Under the lock: no stored session and still Pending means the hold is released
    /// (Expired; settled only when <paramref name="settle"/>); a stored session means a parallel request won and it is returned.
    /// </summary>
    private async Task<CheckoutResult> ReleaseAsync(Stored held, bool resumed, bool settle, CancellationToken ct,
        string? detail = null)
    {
        var result = await rooms.RunAsync<Stored?>(held.RoomId, async (locked, token) =>
        {
            var booking = await locked.Db.Bookings.SingleAsync(b => b.Id == held.Id, token);
            if (booking.StripeSessionId is not null)
                return BookingRules.IsHoldLive(booking, locked.NowUtc)
                    ? held with { SessionId = booking.StripeSessionId, Url = booking.CheckoutUrl, HoldExpiresUtc = booking.HoldExpiresUtc }
                    : null;
            if (booking.Status == BookingStatus.Pending)
            {
                BookingRules.Expire(booking, locked.NowUtc, ChangedBy.System, settle);
                await locked.Db.SaveChangesAsync(token);
            }

            return null;
        }, ct);

        if (result is not null && result.Url is not null)
            return ResultOf(result, resumed);

        logger.LogWarning("Checkout of booking {BookingId} could not start and the hold was released ({Settled}): {Detail}",
            held.Id, settle ? "settled" : "outcome unknown", detail);
        throw new AppException(ErrorCodes.PaymentUnavailable, UnavailableText);
    }

    private async Task ExpireQuietlyAsync(IPaymentGateway payments, string sessionId, int bookingId)
    {
        try
        {
            // Not the caller's token: the session must not stay payable because a browser went away.
            var expiry = await payments.ExpireSessionAsync(sessionId, CancellationToken.None);
            if (expiry.Kind == SessionExpiryKind.Unavailable)
                logger.LogWarning("Booking {BookingId}: the extra payment session could not be expired now; the hold worker will", bookingId);
        }
        catch (Exception e)
        {
            logger.LogError(e, "Booking {BookingId}: expiring the extra payment session failed", bookingId);
        }
    }

    private async Task<Stored> ReadAsync(int bookingId, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Bookings.AsNoTracking().Where(b => b.Id == bookingId)
            .Select(b => new Stored(b.Id, b.RoomId, b.Status, b.HoldExpiresUtc, b.StripeSessionId, b.CheckoutUrl,
                b.Total, b.CheckIn, b.CheckOut, b.Room!.Name, b.Room.Hotel!.Name, b.Guests))
            .SingleAsync(ct);
    }

    /// <summary>Derived only from the stored booking, so every repeat matches the first request.</summary>
    private static CheckoutSessionRequest Describe(Stored booking) => new(
        booking.Id,
        BookingRules.Reference(booking.Id),
        $"{booking.RoomName}, {booking.HotelName}",
        string.Create(CultureInfo.InvariantCulture,
            $"{booking.CheckIn:d MMM yyyy} to {booking.CheckOut:d MMM yyyy}, {BookingRules.Nights(booking.CheckIn, booking.CheckOut)} night(s)"),
        BookingRules.ToCents(booking.Total),
        BookingRules.ProviderCurrency,
        DateTime.SpecifyKind(booking.HoldExpiresUtc!.Value + BookingRules.SessionGrace, DateTimeKind.Utc),
        $"hms-checkout-{booking.Id}");

    private static CheckoutResult ResultOf(Stored booking, bool resumed) => new(booking.Id,
        BookingRules.Reference(booking.Id), booking.Url!, DateTime.SpecifyKind(booking.HoldExpiresUtc!.Value, DateTimeKind.Utc),
        resumed);
}
