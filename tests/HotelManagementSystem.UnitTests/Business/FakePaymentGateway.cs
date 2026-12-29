using System.Collections.Concurrent;
using Business.Payments;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>
/// A payment gateway that exists only in tests (architecture 6.8). By default it behaves like Stripe: one session per
/// idempotency key, a repeat returns the same session. <see cref="OnCreate"/> scripts any other outcome of a call.
/// </summary>
internal sealed class FakePaymentGateway : IPaymentGateway
{
    public sealed record Session(string Id, string Url, CheckoutSessionRequest Request)
    {
        public SessionState State { get; set; } = SessionState.Open;
        public bool Paid { get; set; }
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, Session> _byKey = new();
    private readonly ConcurrentDictionary<string, Session> _byId = new();
    private int _creates;
    private int _expires;

    /// <summary>Called for every create, with its 1-based number. Null answers with the default behaviour.</summary>
    public Func<int, CheckoutSessionRequest, Task<SessionCreation?>>? OnCreate { get; set; }

    public int CreateCalls => _creates;
    public int ExpireCalls => _expires;
    public List<CheckoutSessionRequest> Requests { get; } = [];

    public IReadOnlyList<Session> Sessions { get { lock (_gate) return [.. _byKey.Values]; } }
    public int OpenSessions => Sessions.Count(s => s.State == SessionState.Open);

    public async Task<SessionCreation> CreateSessionAsync(CheckoutSessionRequest request, CancellationToken ct)
    {
        int number;
        lock (_gate)
        {
            number = ++_creates;
            Requests.Add(request);
        }

        if (OnCreate is not null && await OnCreate(number, request) is { } scripted)
            return scripted;
        return Create(request);
    }

    /// <summary>Creates, or returns the existing session of the key, as the provider does.</summary>
    public SessionCreation Create(CheckoutSessionRequest request)
    {
        lock (_gate)
        {
            if (!_byKey.TryGetValue(request.IdempotencyKey, out var session))
            {
                var id = $"cs_test_{_byKey.Count + 1}_{request.BookingId}";
                session = new Session(id, $"https://pay.example.test/{id}", request);
                _byKey[request.IdempotencyKey] = session;
                _byId[id] = session;
            }

            return SessionCreation.Created(session.Id, session.Url);
        }
    }

    // ---- Refunds. A payment (intent) with the money received, and the refunds made against it, by this system or "in the console".

    public sealed class FakeRefund(string id, string intentId, long amount, string? key)
    {
        public string Id { get; } = id;
        public string IntentId { get; } = intentId;
        public long Amount { get; } = amount;
        public string? Key { get; } = key;
        public RefundStatus Status { get; set; } = RefundStatus.Succeeded;
        public string? FailureReason { get; set; }
        public RefundInfo Info => new(Id, Status, Amount, FailureReason);
    }

    private readonly Dictionary<string, (long Received, string Currency)> _intents = new();
    private readonly List<FakeRefund> _refunds = [];
    private int _refundCreates;

    /// <summary>The status a refund this system asks for starts with. Cards answer at once; others stay pending.</summary>
    public RefundStatus NewRefundStatus { get; set; } = RefundStatus.Succeeded;

    /// <summary>Called for every create of a refund with its 1-based number; null answers with the default behaviour.</summary>
    public Func<int, RefundRequest, Task<RefundCreation?>>? OnCreateRefund { get; set; }

    public int RefundCreateCalls => _refundCreates;

    public IReadOnlyList<FakeRefund> Refunds { get { lock (_gate) return [.. _refunds]; } }

    /// <summary>Money received for a payment.</summary>
    public void AddPayment(string intentId, long cents, string currency = "usd")
    {
        lock (_gate)
            _intents[intentId] = (cents, currency);
    }

    /// <summary>A refund made outside this system, for example in the provider's dashboard.</summary>
    public FakeRefund AddConsoleRefund(string intentId, long cents, RefundStatus status = RefundStatus.Succeeded)
    {
        lock (_gate)
        {
            var refund = new FakeRefund($"re_console_{_refunds.Count + 1}", intentId, cents, null) { Status = status };
            _refunds.Add(refund);
            return refund;
        }
    }

    /// <summary>What really was refunded or is on its way: the sum of refunds that count.</summary>
    public long RefundedCents(string intentId)
    {
        lock (_gate)
            return _refunds.Where(r => r.IntentId == intentId && r.Info.Counts).Sum(r => r.Amount);
    }

    public Task<RefundLookup> GetRefundAsync(string refundId, CancellationToken ct)
    {
        lock (_gate)
            return Task.FromResult(_refunds.FirstOrDefault(r => r.Id == refundId) is { } r ? RefundLookup.Found(r.Info) : RefundLookup.NotFound());
    }

    public Task<PaymentIntentLookup> GetPaymentAsync(string paymentIntentId, CancellationToken ct)
    {
        lock (_gate)
            return Task.FromResult(_intents.TryGetValue(paymentIntentId, out var p)
                ? PaymentIntentLookup.Found(new PaymentIntentInfo(paymentIntentId, p.Received, p.Currency))
                : PaymentIntentLookup.NotFound());
    }

    public Task<RefundList> ListRefundsAsync(string paymentIntentId, CancellationToken ct)
    {
        lock (_gate)
            return Task.FromResult(_intents.ContainsKey(paymentIntentId)
                ? RefundList.Found([.. _refunds.Where(r => r.IntentId == paymentIntentId).Select(r => r.Info)])
                : RefundList.NotFound());
    }

    public async Task<RefundCreation> CreateRefundAsync(RefundRequest request, CancellationToken ct)
    {
        var number = Interlocked.Increment(ref _refundCreates);
        if (OnCreateRefund is not null && await OnCreateRefund(number, request) is { } scripted)
            return scripted;
        return CreateRefundCore(request);
    }

    /// <summary>The provider's own behaviour, without a script.</summary>
    public RefundCreation CreateRefundCore(RefundRequest request)
    {
        lock (_gate)
        {
            // The same key returns the same refund, as the provider does.
            if (_refunds.FirstOrDefault(r => r.Key == request.IdempotencyKey) is { } same)
                return same.Amount == request.AmountCents
                    ? RefundCreation.Created(same.Info)
                    : RefundCreation.Refused("idempotency_error");
            if (!_intents.TryGetValue(request.PaymentIntentId, out var payment))
                return RefundCreation.Refused("resource_missing");
            var open = _refunds.Where(r => r.IntentId == request.PaymentIntentId && r.Info.Counts).Sum(r => r.Amount);
            if (open >= payment.Received)
                return RefundCreation.AlreadyRefunded();
            if (request.AmountCents > payment.Received - open)
                return RefundCreation.Refused("amount_too_large");
            var refund = new FakeRefund($"re_test_{_refunds.Count + 1}", request.PaymentIntentId, request.AmountCents, request.IdempotencyKey)
            {
                Status = NewRefundStatus,
            };
            _refunds.Add(refund);
            return RefundCreation.Created(refund.Info);
        }
    }

    public Task<SessionLookup> GetSessionAsync(string sessionId, CancellationToken ct) =>
        Task.FromResult(_byId.TryGetValue(sessionId, out var s)
            ? SessionLookup.Found(new PaymentSession(s.Id, s.State, s.Paid, s.Request.BookingId,
                s.Request.Currency, s.Request.AmountCents, null))
            : SessionLookup.NotFound());

    public Task<SessionExpiry> ExpireSessionAsync(string sessionId, CancellationToken ct)
    {
        Interlocked.Increment(ref _expires);
        if (!_byId.TryGetValue(sessionId, out var session))
            return Task.FromResult(SessionExpiry.NotFound());
        lock (_gate)
        {
            if (session.State != SessionState.Open)
                return Task.FromResult(SessionExpiry.NotOpen());
            session.State = SessionState.Expired;
            return Task.FromResult(SessionExpiry.Expired());
        }
    }
}

/// <summary>
/// A clock that reads as <see cref="ControlledTime"/> but whose timers fire at once and whose stopwatch jumps a second
/// per reading, so the 10 second wait of checkout takes no real time.
/// </summary>
internal sealed class SpedUpTime(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;
    private long _ticks;

    public void Set(DateTimeOffset now) => _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public override long TimestampFrequency => 1_000;

    public override long GetTimestamp() => Interlocked.Add(ref _ticks, 1_000);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        System.CreateTimer(callback, state, TimeSpan.FromMilliseconds(5), Timeout.InfiniteTimeSpan);
}
