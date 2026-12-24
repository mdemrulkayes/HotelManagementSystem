using Business.Payments;
using Business.Shared;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;
using DataAccess.Data;
using BookingStatus = DataAccess.Data.BookingStatus;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>
/// Every row of the outcome table of architecture 6.3, alone and against a parallel identical request. No case may
/// expire a booking whose session is stored, settle an unknown outcome, or leave two payable sessions.
/// </summary>
public sealed class CheckoutOutcomeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly DateOnly Day = BookingShop.Day10;

    private static Task<CheckoutResult> Same(BookingShop shop) => shop.CheckoutAsync(BookingShop.Ann, Day, Day.AddDays(2));

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "timed out waiting");
            await Task.Delay(20, Token);
        }
    }

    [Fact]
    public async Task Two_identical_requests_at_once_make_one_booking_and_one_session()
    {
        await using var shop = await BookingShop.OpenAsync();

        var results = await Task.WhenAll(Task.Run(() => Same(shop), Token), Task.Run(() => Same(shop), Token));

        var booking = Assert.Single(await shop.AllAsync());
        var session = Assert.Single(shop.Gateway.Sessions);
        Assert.All(results, r => Assert.Equal((booking.Id, session.Url), (r.BookingId, r.PaymentUrl)));
        Assert.Single(results, r => r.Resumed);
        Assert.Equal(session.Id, booking.StripeSessionId);
        Assert.Equal(BookingStatus.Pending, booking.Status);
        Assert.Null(booking.PaymentSettledUtc);
    }

    [Fact]
    public async Task Key_in_use_waits_for_the_other_request_and_returns_its_session()
    {
        await using var shop = await BookingShop.OpenAsync();
        var inside = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        shop.Gateway.OnCreate = async (number, request) =>
        {
            if (number == 1)
            {
                // The first request is still creating the session.
                inside.SetResult();
                await release.Task;
                return null;
            }

            return SessionCreation.KeyInUse();
        };

        var first = Task.Run(() => Same(shop), Token);
        await inside.Task;
        var second = Task.Run(() => Same(shop), Token);
        await WaitUntilAsync(() => shop.Gateway.CreateCalls >= 3);   // the second one keeps asking
        Assert.False(second.IsCompleted);
        release.SetResult();
        var results = await Task.WhenAll(first, second);

        var booking = Assert.Single(await shop.AllAsync());
        Assert.Single(shop.Gateway.Sessions);
        Assert.All(results, r => Assert.Equal(booking.Id, r.BookingId));
        Assert.Equal(BookingStatus.Pending, booking.Status);
        Assert.Equal(0, shop.Gateway.ExpireCalls);
    }

    [Fact]
    public async Task Key_in_use_for_ten_seconds_is_unavailable_and_changes_nothing()
    {
        await using var shop = await BookingShop.OpenAsync(new SpedUpTime(BookingShop.Now));
        shop.Gateway.OnCreate = (_, _) => Task.FromResult<SessionCreation?>(SessionCreation.KeyInUse());

        var failure = await Assert.ThrowsAsync<AppException>(() => Same(shop));

        Assert.Equal(ErrorCodes.PaymentUnavailable, failure.Code);
        var booking = Assert.Single(await shop.AllAsync());
        Assert.Equal(BookingStatus.Pending, booking.Status);
        Assert.Null(booking.PaymentSettledUtc);
        Assert.Null(booking.StripeSessionId);
        Assert.True(shop.Gateway.CreateCalls > 2);
    }

    [Fact]
    public async Task A_definite_refusal_releases_the_hold_settles_it_and_frees_the_dates()
    {
        await using var shop = await BookingShop.OpenAsync();
        shop.Gateway.OnCreate = (_, _) => Task.FromResult<SessionCreation?>(SessionCreation.Refused("card_declined"));

        var failure = await Assert.ThrowsAsync<AppException>(() => Same(shop));

        Assert.Equal(ErrorCodes.PaymentUnavailable, failure.Code);
        Assert.DoesNotContain("declined", failure.Message);
        var booking = await shop.LoadAsync(Assert.Single(await shop.AllAsync()).Id);
        Assert.Equal(BookingStatus.Expired, booking.Status);
        Assert.NotNull(booking.PaymentSettledUtc);
        Assert.Equal([BookingStatus.Pending, BookingStatus.Expired],
            booking.StatusChanges.OrderBy(c => c.Id).Select(c => c.Status!.Value));
        Assert.Equal("System", booking.StatusChanges.OrderBy(c => c.Id).Last().ActorName);
        // The room is searchable again and bookable.
        shop.Gateway.OnCreate = null;
        Assert.NotNull((await Same(shop)).PaymentUrl);
    }

    [Fact]
    public async Task An_unknown_outcome_releases_the_hold_but_is_never_settled()
    {
        await using var shop = await BookingShop.OpenAsync();
        shop.Gateway.OnCreate = (_, _) => Task.FromResult<SessionCreation?>(SessionCreation.Unknown("timeout"));

        var failure = await Assert.ThrowsAsync<AppException>(() => Same(shop));

        Assert.Equal(ErrorCodes.PaymentUnavailable, failure.Code);
        var booking = Assert.Single(await shop.AllAsync());
        Assert.Equal(BookingStatus.Expired, booking.Status);
        Assert.Null(booking.PaymentSettledUtc);
    }

    [Fact]
    public async Task A_timeout_after_the_session_was_created_leaves_it_for_the_worker_to_find()
    {
        await using var shop = await BookingShop.OpenAsync();
        shop.Gateway.OnCreate = (_, request) =>
        {
            shop.Gateway.Create(request);   // Stripe made it, the answer never arrived
            return Task.FromResult<SessionCreation?>(SessionCreation.Unknown("timeout"));
        };

        await Assert.ThrowsAsync<AppException>(() => Same(shop));

        var booking = Assert.Single(await shop.AllAsync());
        Assert.Equal(BookingStatus.Expired, booking.Status);
        Assert.Null(booking.PaymentSettledUtc);
        Assert.Null(booking.StripeSessionId);
        // The session exists and is payable until it expires (hold plus five minutes); money would find the booking by its metadata.
        Assert.Equal(1, shop.Gateway.OpenSessions);
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("unknown")]
    public async Task A_failure_of_one_request_does_not_expire_a_booking_whose_session_a_parallel_request_stored(string kind)
    {
        await using var shop = await BookingShop.OpenAsync();
        var slowInside = new TaskCompletionSource();
        var otherDone = new TaskCompletionSource();
        shop.Gateway.OnCreate = async (number, request) =>
        {
            if (number == 1)
            {
                slowInside.SetResult();
                await otherDone.Task;   // the parallel request has stored its session by now
                return kind == "refused" ? SessionCreation.Refused("x") : SessionCreation.Unknown("x");
            }

            return null;
        };

        var slow = Task.Run(() => Same(shop), Token);
        await slowInside.Task;
        var fast = await Same(shop);
        otherDone.SetResult();
        var slowResult = await slow;

        var booking = Assert.Single(await shop.AllAsync());
        Assert.Equal(BookingStatus.Pending, booking.Status);
        Assert.Null(booking.PaymentSettledUtc);
        Assert.Equal(fast.PaymentUrl, slowResult.PaymentUrl);
        Assert.Equal(booking.StripeSessionId, Assert.Single(shop.Gateway.Sessions).Id);
        Assert.Equal(0, shop.Gateway.ExpireCalls);
    }

    [Fact]
    public async Task A_session_that_arrives_after_the_hold_was_released_is_expired_and_the_guest_is_told_the_room_is_gone()
    {
        await using var shop = await BookingShop.OpenAsync();
        var releaser = Task.FromResult<CheckoutResult>(null!);
        shop.Gateway.OnCreate = async (number, request) =>
        {
            if (number == 1)
            {
                // Wait for the parallel request to get as far as the provider, then fail without a session.
                await WaitUntilAsync(() => shop.Gateway.CreateCalls >= 2);
                return SessionCreation.Unknown("timeout");
            }

            // The parallel request's session is made only after the first one has released the hold.
            await WaitUntilAsync(() => shop.AllAsync().GetAwaiter().GetResult().All(b => b.Status == BookingStatus.Expired));
            return null;
        };

        var first = Task.Run(() => Same(shop), Token);
        var second = Task.Run(() => Same(shop), Token);
        var outcomes = await Task.WhenAll(Capture(first), Capture(second));
        _ = releaser;

        Assert.Equal([ErrorCodes.PaymentUnavailable, ErrorCodes.RoomUnavailable], outcomes.Select(o => o.Code).Order());
        var booking = Assert.Single(await shop.AllAsync());
        Assert.Equal(BookingStatus.Expired, booking.Status);
        Assert.Null(booking.StripeSessionId);
        // Nothing stays payable: the late session was expired at the provider.
        Assert.Equal(0, shop.Gateway.OpenSessions);
        Assert.Equal(1, shop.Gateway.ExpireCalls);
    }

    private static async Task<AppException> Capture(Task task)
    {
        try
        {
            await task;
        }
        catch (AppException e)
        {
            return e;
        }

        throw new InvalidOperationException("expected a failure");
    }

    [Fact]
    public async Task A_gateway_that_throws_counts_as_an_unknown_outcome()
    {
        await using var shop = await BookingShop.OpenAsync();
        shop.Gateway.OnCreate = (_, _) => throw new InvalidOperationException("bug");

        var failure = await Assert.ThrowsAsync<AppException>(() => Same(shop));

        Assert.Equal(ErrorCodes.PaymentUnavailable, failure.Code);
        var booking = Assert.Single(await shop.AllAsync());
        Assert.Equal(BookingStatus.Expired, booking.Status);
        Assert.Null(booking.PaymentSettledUtc);
    }

    [Fact]
    public async Task Without_a_registered_gateway_checkout_is_unavailable_and_leaves_no_hold()
    {
        await using var shop = await BookingShop.OpenAsync(gateway: false);

        var failure = await Assert.ThrowsAsync<AppException>(() => Same(shop));

        Assert.Equal(ErrorCodes.PaymentUnavailable, failure.Code);
        var booking = Assert.Single(await shop.AllAsync());
        Assert.Equal(BookingStatus.Expired, booking.Status);
        Assert.NotNull(booking.PaymentSettledUtc);
        Assert.Null(booking.StripeSessionId);
    }
}
