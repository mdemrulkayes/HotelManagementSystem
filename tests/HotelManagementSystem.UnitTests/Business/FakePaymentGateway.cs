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
