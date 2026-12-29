using Business.Bookings;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;

namespace HotelManagementSystem.UnitTests.Admin;

/// <summary>An admin bookings service that answers from lists and records the calls, so pages are tested against the contract only.</summary>
internal sealed class FakeBookingAdmin : FakeService, IBookingAdminService
{
    public List<BookingRow> Rows { get; } = [];
    public Dictionary<int, BookingDetail> Details { get; } = [];
    public BookingListQuery? LastQuery { get; private set; }
    public List<string> Calls { get; } = [];

    /// <summary>Thrown by the next action (check in, check out, cancel, retry) instead of doing it.</summary>
    public Exception? ActionFailure { get; set; }

    /// <summary>What an action answers; by default the stored detail with the status the action leads to.</summary>
    public Func<string, BookingDetail, BookingDetail>? AfterAction { get; set; }

    public Task<PagedResult<BookingRow>> ListAsync(Actor a, BookingListQuery q, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin);
        LastQuery = q;
        var all = Rows.Where(r => (q.Status is null || r.Status == q.Status) && (!q.NeedsReviewOnly || r.NeedsReview)).ToList();
        return Task.FromResult(new PagedResult<BookingRow>(all.Skip((q.Page - 1) * 25).Take(25).ToList(), q.Page, 25, all.Count));
    }

    public Task<BookingDetail> GetAsync(Actor a, int id, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin);
        return Task.FromResult(Details.TryGetValue(id, out var detail) ? detail : throw new AppException(ErrorCodes.NotFound, "Booking not found."));
    }

    public Task<BookingDetail> CheckInAsync(Actor a, int id, string version, CancellationToken ct) => Act(a, "check-in", id, version);
    public Task<BookingDetail> CheckOutAsync(Actor a, int id, string version, CancellationToken ct) => Act(a, "check-out", id, version);
    public Task<BookingDetail> CancelAsync(Actor a, int id, string version, CancellationToken ct) => Act(a, "cancel", id, version);
    public Task<BookingDetail> RetryRefundAsync(Actor a, int id, string version, CancellationToken ct) => Act(a, "retry", id, version);

    private Task<BookingDetail> Act(Actor a, string name, int id, string version)
    {
        Enter(a, AppRoles.Admin);
        Calls.Add($"{name} {id} {version}");
        if (ActionFailure is not null)
            throw ActionFailure;
        var detail = Details[id];
        return Task.FromResult(AfterAction?.Invoke(name, detail) ?? detail);
    }

    public static BookingRow Row(int id, string guest = "J Bloggs", BookingStatus status = BookingStatus.Confirmed,
        RefundState refund = RefundState.None, bool needsReview = false, string? note = null) => new(id, $"HB-{id:D6}", guest,
        "Harbour", "Sea 2", new DateOnly(2027, 1, 12), new DateOnly(2027, 1, 15), 361.50m, 36.15m, 397.65m, status, refund,
        needsReview, note);

    public static ActionState Yes => ActionState.Yes;
    public static ActionState No(string reason) => ActionState.No(reason);

    public static BookingDetail Detail(int id = 1042, BookingStatus status = BookingStatus.Confirmed,
        RefundState refund = RefundState.None, bool paid = true, string guest = "J Bloggs", ActionState? checkIn = null,
        ActionState? checkOut = null, ActionState? cancel = null, ActionState? retry = null, string version = "v1",
        IReadOnlyList<BookingEvent>? history = null) => new(Row(id, guest, status, refund), "j@example.test", "+1 555 0100", 2, 120.50m,
        10m, 2, new DateOnly(2027, 1, 10), refund == RefundState.Failed ? "Card closed" : null, paid ? "pi_123" : null,
        refund == RefundState.Failed ? "re_9" : null, EmailOutcome.NotDue, EmailOutcome.NotDue,
        history ?? [new BookingEvent(BookingStatus.Confirmed, null, new DateTime(2027, 1, 1, 9, 30, 0, DateTimeKind.Utc), "System")],
        checkIn ?? ActionState.No("Check-in opens on 12 Jan 2027."), checkOut ?? ActionState.No("Only a checked-in booking can be checked out."),
        cancel ?? ActionState.Yes, retry ?? ActionState.No("Only a failed refund can be retried."), version);
}

/// <summary>The base of the booking page tests: the admin page host plus the fake bookings service.</summary>
public abstract class BookingPageTestBase : AdminTestBase
{
    internal FakeBookingAdmin Bookings { get; } = new();

    protected BookingPageTestBase() =>
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<IBookingAdminService>(Services, Bookings);
}
