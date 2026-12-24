using Business.Payments;
using Business.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using BookingStatus = DataAccess.Data.BookingStatus;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>
/// The fake gateway as the payment use cases see it: paying and expiring exclude each other as they do at the provider,
/// sessions carry a payment intent, and a test can rewrite what a session says or take the provider down.
/// </summary>
internal sealed class PayingGateway(FakePaymentGateway inner) : IPaymentGateway
{
    private readonly object _gate = new();

    public bool Down { get; set; }
    public Func<PaymentSession, PaymentSession>? Rewrite { get; set; }
    public Func<string, Exception?>? FailFor { get; set; }
    public int ExpireCalls;

    public Task<SessionCreation> CreateSessionAsync(CheckoutSessionRequest request, CancellationToken ct) =>
        inner.CreateSessionAsync(request, ct);

    public async Task<SessionLookup> GetSessionAsync(string sessionId, CancellationToken ct)
    {
        if (Down)
            return SessionLookup.Unavailable();
        if (FailFor?.Invoke(sessionId) is { } failure)
            throw failure;
        SessionLookup found;
        lock (_gate)
            found = inner.GetSessionAsync(sessionId, ct).Result;
        if (found.Session is not { } s)
            return found;
        s = s with { PaymentIntentId = $"pi_{s.Id}" };
        return SessionLookup.Found(Rewrite is null ? s : Rewrite(s));
    }

    public Task<SessionExpiry> ExpireSessionAsync(string sessionId, CancellationToken ct)
    {
        Interlocked.Increment(ref ExpireCalls);
        if (Down)
            return Task.FromResult(SessionExpiry.Unavailable());
        if (FailFor?.Invoke(sessionId) is { } failure)
            throw failure;
        lock (_gate)
            return inner.ExpireSessionAsync(sessionId, ct);
    }

    /// <summary>The guest pays: only an open session can be paid.</summary>
    public bool Pay(string sessionId)
    {
        lock (_gate)
        {
            var session = inner.Sessions.Single(s => s.Id == sessionId);
            if (session.State != SessionState.Open)
                return false;
            session.State = SessionState.Complete;
            session.Paid = true;
            return true;
        }
    }

    public SessionState StateOf(string sessionId) => inner.Sessions.Single(s => s.Id == sessionId).State;
}

/// <summary>A <see cref="BookingShop"/> with the payment use cases built on it.</summary>
internal sealed class PaymentShop : IAsyncDisposable
{
    private PaymentShop(BookingShop shop) => (Shop, Gateway) = (shop, new PayingGateway(shop.Gateway));

    public BookingShop Shop { get; }
    public PayingGateway Gateway { get; }

    public static async Task<PaymentShop> OpenAsync(string zone = "Etc/UTC") => new(await BookingShop.OpenAsync(zone: zone));

    public ProcessSession Process() => new(Gateway, Shop.Database.Factory(), Shop.Lock(), NullLogger<ProcessSession>.Instance);

    public CheckPayment Check() => new(Shop.Database.Factory(), Process());

    public AbandonCheckout Abandon() => new(Gateway, Shop.Database.Factory(), Process(), new ReleaseHold(Shop.Lock()),
        NullLogger<AbandonCheckout>.Instance);

    public SettleHold Settle() => new(Gateway, Shop.Database.Factory(), Process(), new ReleaseHold(Shop.Lock()), Shop.Time,
        NullLogger<SettleHold>.Instance);

    public static DateTime Live => BookingShop.Now.UtcDateTime.AddMinutes(10);
    public static DateTime Lapsed => BookingShop.Now.UtcDateTime.AddHours(-1);

    /// <summary>A booking row of the given status with a stored session of the right amount, as checkout leaves it. Total is 110.</summary>
    public async Task<(int Id, string SessionId)> BookingAsync(BookingStatus status, DateTime? hold = null, DateOnly? checkIn = null,
        int nights = 2, Actor? owner = null, int? roomId = null)
    {
        var from = checkIn ?? BookingShop.Day10;
        var id = await Shop.InsertAsync(owner ?? BookingShop.Ann, from, from.AddDays(nights), status,
            hold ?? (status == BookingStatus.Pending ? Live : null), roomId);
        var session = await SessionAsync(id);
        return (id, session);
    }

    public async Task<string> SessionAsync(int bookingId, long cents = 11000, string currency = "usd")
    {
        var created = Shop.Gateway.Create(new CheckoutSessionRequest(bookingId, BookingRules.Reference(bookingId), "Room", "Dates",
            cents, currency, BookingShop.Now.UtcDateTime.AddHours(1), $"hms-checkout-{bookingId}-{Guid.NewGuid():N}"));
        await using var db = Shop.Database.Context();
        await db.Bookings.Where(b => b.Id == bookingId)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.StripeSessionId, created.SessionId), TestContext.Current.CancellationToken);
        return created.SessionId!;
    }

    public async Task SetAsync(int bookingId, Action<Booking> change)
    {
        await using var db = Shop.Database.Context();
        var booking = await db.Bookings.SingleAsync(b => b.Id == bookingId, TestContext.Current.CancellationToken);
        change(booking);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public ValueTask DisposeAsync() => Shop.DisposeAsync();
}
