using Business.Payments;
using Business.Shared;
using DataAccess.Data;
using BookingStatus = DataAccess.Data.BookingStatus;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>Architecture 6.6, every step, on a real SQL Server with the fake provider. Money must leave exactly once.</summary>
public sealed class RefundTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static DateTime Now => BookingShop.Now.UtcDateTime;
    private const long Total = 11000;

    private static async Task<Booking> LoadAsync(PaymentShop shop, int id) => await shop.Shop.LoadAsync(id);

    [Fact]
    public async Task A_cancelled_paid_booking_is_refunded_in_full_once_and_ends_Refunded()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, intent) = await shop.CancelledAsync();
        Assert.Equal(RefundState.Pending, (await LoadAsync(shop, id)).RefundState);

        Assert.Equal(RefundOutcome.Refunded, await shop.Refunds().HandleAsync(id, Token));

        var booking = await LoadAsync(shop, id);
        Assert.Equal((BookingStatus.Cancelled, RefundState.Refunded), (booking.Status, booking.RefundState));
        var refund = Assert.Single(shop.Gateway.Refunds());
        Assert.Equal((Total, intent, $"hms-refund-{id}-0"), (refund.Amount, refund.IntentId, refund.Key));
        Assert.Equal(refund.Id, booking.RefundId);
        Assert.Null(booking.RefundNextTryUtc);
        Assert.Contains(booking.StatusChanges, c => c.RefundState == RefundState.Refunded);
        // Again and again: nothing more.
        Assert.Equal(RefundOutcome.NotDue, await shop.Refunds().HandleAsync(id, Token));
        Assert.Equal(1, shop.Gateway.RefundCreateCalls);
    }

    [Fact]
    public async Task A_pending_refund_is_read_again_after_1_minute_10_minutes_then_hourly_and_never_repeated()
    {
        await using var shop = await PaymentShop.OpenAsync();
        shop.Gateway.NewRefundStatus = RefundStatus.Pending;
        var (id, _) = await shop.CancelledAsync();

        Assert.Equal(RefundOutcome.Pending, await shop.Refunds().HandleAsync(id, Token));
        var booking = await LoadAsync(shop, id);
        Assert.Equal(Now.AddMinutes(1), booking.RefundNextTryUtc);
        Assert.NotNull(booking.RefundId);
        Assert.Empty(await shop.Refunds().DueAsync(0, 10, Token));
        Assert.Equal(RefundOutcome.NotDue, await shop.Refunds().HandleAsync(id, Token));

        var at = Now.AddMinutes(1);
        foreach (var next in new[] { 10.0, 60.0, 60.0 })
        {
            shop.Shop.Clock.Set(new DateTimeOffset(at, TimeSpan.Zero).AddSeconds(5));   // the worker is a few seconds late
            Assert.Equal([id], await shop.Refunds().DueAsync(0, 10, Token));
            Assert.Equal(RefundOutcome.Pending, await shop.Refunds().HandleAsync(id, Token));
            at = at.AddSeconds(5).AddMinutes(next);
            Assert.Equal(at, (await LoadAsync(shop, id)).RefundNextTryUtc);
        }

        Assert.Equal(1, shop.Gateway.RefundCreateCalls);

        // Stripe finishes the refund: Refunded, still one refund.
        shop.Gateway.Refunds().Single().Status = RefundStatus.Succeeded;
        shop.Shop.Clock.Set(new DateTimeOffset(at, TimeSpan.Zero));
        Assert.Equal(RefundOutcome.Refunded, await shop.Refunds().HandleAsync(id, Token));
        Assert.Equal(1, shop.Gateway.RefundCreateCalls);
        Assert.Equal(RefundState.Refunded, (await LoadAsync(shop, id)).RefundState);
    }

    [Theory]
    [InlineData(RefundStatus.Failed, "lost_or_stolen_card", "Stripe could not complete the refund (lost_or_stolen_card)")]
    [InlineData(RefundStatus.Canceled, null, "Stripe could not complete the refund")]
    public async Task A_refund_that_failed_or_was_canceled_becomes_Failed_with_a_reason(RefundStatus status, string? why, string reason)
    {
        await using var shop = await PaymentShop.OpenAsync();
        shop.Gateway.NewRefundStatus = RefundStatus.Pending;
        var (id, _) = await shop.CancelledAsync();
        await shop.Refunds().HandleAsync(id, Token);
        var open = shop.Gateway.Refunds().Single();
        open.Status = status;
        open.FailureReason = why;
        shop.Shop.Clock.Set(BookingShop.Now.AddMinutes(2));

        Assert.Equal(RefundOutcome.Failed, await shop.Refunds().HandleAsync(id, Token));

        var booking = await LoadAsync(shop, id);
        Assert.Equal((RefundState.Failed, reason), (booking.RefundState, booking.RefundFailureReason));
        Assert.Equal(BookingStatus.Cancelled, booking.Status);
    }

    [Fact]
    public async Task A_failed_refund_does_not_count_so_the_admin_retry_refunds_again_and_money_leaves_once()
    {
        await using var shop = await PaymentShop.OpenAsync();
        shop.Gateway.NewRefundStatus = RefundStatus.Failed;
        var (id, intent) = await shop.CancelledAsync();
        Assert.Equal(RefundOutcome.Failed, await shop.Refunds().HandleAsync(id, Token));
        Assert.Equal(0, shop.Gateway.RefundedCents(intent));

        var version = RowVersions.Encode((await LoadAsync(shop, id)).RowVersion);
        await shop.Retry().HandleAsync(CatalogData.Admin, id, version, Token);
        var retried = await LoadAsync(shop, id);
        Assert.Equal((RefundState.Pending, 1, (string?)null), (retried.RefundState, retried.RefundAttempt, retried.RefundId));

        shop.Gateway.NewRefundStatus = RefundStatus.Succeeded;
        Assert.Equal(RefundOutcome.Refunded, await shop.Refunds().HandleAsync(id, Token));

        Assert.Equal(Total, shop.Gateway.RefundedCents(intent));
        Assert.Equal([$"hms-refund-{id}-0", $"hms-refund-{id}-1"], shop.Gateway.Refunds().Select(r => r.Key).ToArray());
        Assert.Equal(RefundState.Refunded, (await LoadAsync(shop, id)).RefundState);
    }

    [Fact]
    public async Task A_refund_made_in_the_console_counts_and_no_second_one_is_made()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, intent) = await shop.CancelledAsync();
        shop.Gateway.AddConsoleRefund(intent, Total);

        Assert.Equal(RefundOutcome.Refunded, await shop.Refunds().HandleAsync(id, Token));

        Assert.Equal(0, shop.Gateway.RefundCreateCalls);
        Assert.Equal(RefundState.Refunded, (await LoadAsync(shop, id)).RefundState);
    }

    [Fact]
    public async Task A_partial_console_refund_leaves_only_the_rest_to_refund()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, intent) = await shop.CancelledAsync();
        shop.Gateway.AddConsoleRefund(intent, 4000);
        shop.Gateway.AddConsoleRefund(intent, 500, RefundStatus.Failed);   // not counted

        Assert.Equal(RefundOutcome.Refunded, await shop.Refunds().HandleAsync(id, Token));

        Assert.Equal(Total, shop.Gateway.RefundedCents(intent));
        Assert.Equal(7000, shop.Gateway.Refunds().Single(r => r.Key is not null).Amount);
    }

    [Fact]
    public async Task A_console_refund_still_pending_is_followed_and_its_id_stored()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, intent) = await shop.CancelledAsync();
        var open = shop.Gateway.AddConsoleRefund(intent, Total, RefundStatus.Pending);

        Assert.Equal(RefundOutcome.Pending, await shop.Refunds().HandleAsync(id, Token));
        var booking = await LoadAsync(shop, id);
        Assert.Equal((open.Id, RefundState.Pending), (booking.RefundId, booking.RefundState));
        Assert.Equal(0, shop.Gateway.RefundCreateCalls);

        open.Status = RefundStatus.Succeeded;
        shop.Shop.Clock.Set(BookingShop.Now.AddMinutes(2));
        Assert.Equal(RefundOutcome.Refunded, await shop.Refunds().HandleAsync(id, Token));
        Assert.Equal(0, shop.Gateway.RefundCreateCalls);
    }

    [Fact]
    public async Task A_refund_the_provider_no_longer_knows_is_looked_for_again_in_the_list()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, _) = await shop.CancelledAsync();
        await shop.SetAsync(id, b => b.RefundId = "re_gone");

        Assert.Equal(RefundOutcome.Refunded, await shop.Refunds().HandleAsync(id, Token));
        Assert.Equal(1, shop.Gateway.RefundCreateCalls);
        Assert.NotEqual("re_gone", (await LoadAsync(shop, id)).RefundId);
    }

    [Fact]
    public async Task Already_refunded_from_the_provider_returns_to_reading_the_list()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, intent) = await shop.CancelledAsync();
        shop.Gateway.OnCreateRefund = (number, request) =>
        {
            // Somebody refunded in the console between reading the list and asking.
            shop.Gateway.AddConsoleRefund(intent, Total);
            return Task.FromResult<RefundCreation?>(RefundCreation.AlreadyRefunded());
        };

        Assert.Equal(RefundOutcome.Refunded, await shop.Refunds().HandleAsync(id, Token));
        Assert.Equal(Total, shop.Gateway.RefundedCents(intent));
    }

    [Fact]
    public async Task A_definite_refusal_makes_the_refund_Failed_for_the_admin_and_the_cancellation_stands()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, _) = await shop.CancelledAsync();
        shop.Gateway.OnCreateRefund = (_, _) => Task.FromResult<RefundCreation?>(RefundCreation.Refused("charge_disputed"));

        Assert.Equal(RefundOutcome.Failed, await shop.Refunds().HandleAsync(id, Token));

        var booking = await LoadAsync(shop, id);
        Assert.Equal((BookingStatus.Cancelled, RefundState.Failed, "Stripe refused the refund: charge_disputed"),
            (booking.Status, booking.RefundState, booking.RefundFailureReason));
    }

    [Fact]
    public async Task No_payment_at_the_provider_makes_the_refund_Failed()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, _) = await shop.CancelledAsync();
        await shop.SetAsync(id, b => b.PaymentIntentId = "pi_unknown");

        Assert.Equal(RefundOutcome.Failed, await shop.Refunds().HandleAsync(id, Token));
        Assert.Equal("No payment found at Stripe", (await LoadAsync(shop, id)).RefundFailureReason);
        Assert.Equal(0, shop.Gateway.RefundCreateCalls);
    }

    [Fact]
    public async Task An_unreachable_provider_is_retried_after_10s_30s_2min_10min_then_the_refund_fails()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, _) = await shop.CancelledAsync();
        shop.Gateway.Down = true;
        var at = BookingShop.Now;
        foreach (var delay in new[] { TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10) })
        {
            shop.Shop.Clock.Set(at);
            Assert.Equal(RefundOutcome.Retrying, await shop.Refunds().HandleAsync(id, Token));
            Assert.Equal(at.UtcDateTime + delay, (await LoadAsync(shop, id)).RefundNextTryUtc);
            // Not before it is due.
            shop.Shop.Clock.Set(at + delay - TimeSpan.FromSeconds(1));
            Assert.Equal(RefundOutcome.NotDue, await shop.Refunds().HandleAsync(id, Token));
            at += delay;
        }

        shop.Shop.Clock.Set(at);
        Assert.Equal(RefundOutcome.Failed, await shop.Refunds().HandleAsync(id, Token));
        var booking = await LoadAsync(shop, id);
        Assert.Equal((RefundState.Failed, "Stripe could not be reached"), (booking.RefundState, booking.RefundFailureReason));
        Assert.Equal(0, shop.Gateway.RefundCreateCalls);
    }

    [Fact]
    public async Task A_provider_that_comes_back_in_time_refunds_normally_and_the_try_counter_starts_over()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, _) = await shop.CancelledAsync();
        shop.Gateway.Down = true;
        await shop.Refunds().HandleAsync(id, Token);
        shop.Shop.Clock.Set(BookingShop.Now.AddSeconds(10));
        await shop.Refunds().HandleAsync(id, Token);
        Assert.Equal(2, (await LoadAsync(shop, id)).RefundTries);

        shop.Gateway.Down = false;
        shop.Shop.Clock.Set(BookingShop.Now.AddMinutes(1));
        Assert.Equal(RefundOutcome.Refunded, await shop.Refunds().HandleAsync(id, Token));
        Assert.Equal(1, shop.Gateway.RefundCreateCalls);
    }

    [Fact]
    public async Task A_server_error_when_asking_may_have_made_a_refund_so_the_next_try_finds_it_instead_of_repeating()
    {
        await using var shop = await PaymentShop.OpenAsync();
        shop.Gateway.NewRefundStatus = RefundStatus.Pending;
        var (id, intent) = await shop.CancelledAsync();
        var calls = 0;
        shop.Gateway.OnCreateRefund = async (_, request) =>
        {
            if (Interlocked.Increment(ref calls) > 1)
                return null;
            // The refund was made, the answer was lost.
            shop.Gateway.CreateRefundAsyncBypassingScript(request);
            return RefundCreation.Unknown("Stripe answered 502.");
        };

        Assert.Equal(RefundOutcome.Retrying, await shop.Refunds().HandleAsync(id, Token));
        shop.Shop.Clock.Set(BookingShop.Now.AddSeconds(11));
        Assert.Equal(RefundOutcome.Pending, await shop.Refunds().HandleAsync(id, Token));

        Assert.Equal(Total, shop.Gateway.RefundedCents(intent));
        Assert.Single(shop.Gateway.Refunds());
        Assert.Equal(shop.Gateway.Refunds().Single().Id, (await LoadAsync(shop, id)).RefundId);
    }

    [Fact]
    public async Task A_crash_after_the_provider_accepted_the_refund_and_before_the_save_makes_no_second_refund()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, intent) = await shop.CancelledAsync();
        var crash = new FailFirstSave();

        await Assert.ThrowsAsync<TimeoutException>(() => shop.Refunds(crash).HandleAsync(id, Token));

        Assert.Equal(Total, shop.Gateway.RefundedCents(intent));
        var before = await LoadAsync(shop, id);
        Assert.Equal((RefundState.Pending, (string?)null), (before.RefundState, before.RefundId));

        Assert.Equal(RefundOutcome.Refunded, await shop.Refunds().HandleAsync(id, Token));
        Assert.Single(shop.Gateway.Refunds());
        Assert.Equal(Total, shop.Gateway.RefundedCents(intent));
        Assert.Equal(1, shop.Gateway.RefundCreateCalls);
    }

    [Fact]
    public async Task Two_workers_at_once_make_exactly_one_refund_and_one_history_row()
    {
        await using var shop = await PaymentShop.OpenAsync();
        for (var round = 0; round < 10; round++)
        {
            var (id, intent) = await shop.CancelledAsync(BookingShop.Day10.AddDays(round * 4));

            var results = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ =>
                Task.Run(() => shop.Refunds().HandleAsync(id, Token), Token)));

            Assert.Equal(Total, shop.Gateway.RefundedCents(intent));
            Assert.Single(shop.Gateway.Refunds(), r => r.IntentId == intent);
            Assert.Contains(RefundOutcome.Refunded, results);
            var booking = await LoadAsync(shop, id);
            Assert.Equal(RefundState.Refunded, booking.RefundState);
            Assert.Single(booking.StatusChanges, c => c.RefundState == RefundState.Refunded);
        }
    }

    [Fact]
    public async Task Repeated_cancels_and_an_admin_retry_at_once_still_return_the_money_once()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, intent) = await shop.CancelledAsync();
        await Assert.ThrowsAsync<AppException>(() =>
            shop.Cancel().HandleAsync(CatalogData.Admin, id, CancelRule.Admin, null, Token));   // already cancelled
        await Task.WhenAll(shop.Refunds().HandleAsync(id, Token), shop.Refunds().HandleAsync(id, Token));

        Assert.Equal(RefundState.Refunded, (await LoadAsync(shop, id)).RefundState);
        var version = RowVersions.Encode((await LoadAsync(shop, id)).RowVersion);
        await Assert.ThrowsAsync<AppException>(() => shop.Retry().HandleAsync(CatalogData.Admin, id, version, Token));   // only from Failed
        Assert.Equal(Total, shop.Gateway.RefundedCents(intent));
    }

    [Fact]
    public async Task A_cancel_racing_with_the_payment_confirming_ends_either_confirmed_or_cancelled_with_exactly_one_refund()
    {
        await using var shop = await PaymentShop.OpenAsync();
        for (var round = 0; round < 10; round++)
        {
            var (id, session) = await shop.BookingAsync(BookingStatus.Pending, checkIn: BookingShop.Day10.AddDays(round * 4));
            Assert.True(shop.Gateway.Pay(session));
            await Task.WhenAll(
                Task.Run(() => shop.Process().HandleAsync(session, Token), Token),
                Task.Run(async () =>
                {
                    try { await shop.Cancel().HandleAsync(CatalogData.Admin, id, CancelRule.Admin, null, Token); }
                    catch (AppException) { /* not confirmed yet: the cancel is refused */ }
                }, Token),
                Task.Run(() => shop.Process().HandleAsync(session, Token), Token),
                Task.Run(() => shop.Refunds().HandleAsync(id, Token), Token));
            await shop.Refunds().HandleAsync(id, Token);

            var booking = await LoadAsync(shop, id);
            var intent = $"pi_{session}";
            if (booking.Status == BookingStatus.Cancelled)
            {
                Assert.Equal(RefundState.Refunded, booking.RefundState);
                Assert.Equal(Total, shop.Gateway.RefundedCents(intent));
                Assert.Single(shop.Gateway.Refunds(), r => r.IntentId == intent);
            }
            else
            {
                Assert.Equal((BookingStatus.Confirmed, RefundState.None), (booking.Status, booking.RefundState));
                Assert.Equal(0, shop.Gateway.RefundedCents(intent));
            }
        }
    }

    [Fact]
    public async Task A_late_payment_that_cannot_be_confirmed_is_refunded_by_the_worker()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Expired);
        await shop.Shop.InsertAsync(BookingShop.Bob, BookingShop.Day10, BookingShop.Day10.AddDays(2), BookingStatus.Confirmed);
        Assert.True(shop.Gateway.Pay(session));
        Assert.Equal(ProcessOutcome.Refunding, (await shop.Process().HandleAsync(session, Token)).Outcome);

        Assert.Equal(RefundOutcome.Refunded, await shop.Refunds().HandleAsync(id, Token));

        var booking = await LoadAsync(shop, id);
        Assert.Equal((BookingStatus.Expired, RefundState.Refunded), (booking.Status, booking.RefundState));
        Assert.Equal(Total, shop.Gateway.RefundedCents($"pi_{session}"));
    }

    // ---- Migrated bookings: no payment intent stored, a session id supplied by the old browser.

    [Fact]
    public async Task A_migrated_paid_booking_is_refunded_through_its_session_and_the_intent_is_stored()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.MigratedCancelledAsync();
        Assert.Equal(RefundState.Pending, (await LoadAsync(shop, id)).RefundState);

        Assert.Equal(RefundOutcome.Refunded, await shop.Refunds().HandleAsync(id, Token));

        var booking = await LoadAsync(shop, id);
        Assert.Equal($"pi_{session}", booking.PaymentIntentId);
        Assert.Equal(Total, shop.Gateway.RefundedCents($"pi_{session}"));
        Assert.False(booking.NeedsReview);
    }

    [Fact]
    public async Task A_migrated_session_for_another_amount_is_Failed_for_an_admin_to_check()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.MigratedCancelledAsync(cents: 100);

        Assert.Equal(RefundOutcome.Failed, await shop.Refunds().HandleAsync(id, Token));

        var booking = await LoadAsync(shop, id);
        Assert.Equal(RefundState.Failed, booking.RefundState);
        Assert.True(booking.NeedsReview);
        Assert.NotNull(booking.ReviewNote);
        Assert.Equal(0, shop.Gateway.RefundCreateCalls);
        Assert.Null(booking.PaymentIntentId);
        Assert.NotNull(session);
    }

    [Fact]
    public async Task A_migrated_session_that_was_never_paid_or_is_unknown_means_no_payment()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (unpaid, _) = await shop.MigratedCancelledAsync(pay: false);
        var (unknown, _) = await shop.MigratedCancelledAsync(checkIn: BookingShop.Day10.AddDays(5));
        await shop.SetAsync(unknown, b => b.StripeSessionId = "cs_test_nothing");
        var (none, _) = await shop.MigratedCancelledAsync(checkIn: BookingShop.Day10.AddDays(10));
        await shop.SetAsync(none, b => b.StripeSessionId = null);

        foreach (var id in new[] { unpaid, unknown, none })
        {
            Assert.Equal(RefundOutcome.Failed, await shop.Refunds().HandleAsync(id, Token));
            Assert.Equal("No payment found at Stripe", (await LoadAsync(shop, id)).RefundFailureReason);
        }

        Assert.Equal(0, shop.Gateway.RefundCreateCalls);
    }

    [Fact]
    public async Task A_migrated_session_whose_payment_already_belongs_to_another_booking_is_Failed_for_an_admin()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (first, session) = await shop.CancelledAsync();
        var other = await shop.Shop.InsertAsync(BookingShop.Ann, BookingShop.Day10.AddDays(10), BookingShop.Day10.AddDays(12), BookingStatus.Confirmed);
        await shop.SetAsync(other, b =>
        {
            b.LegacyIsPaid = true;
            b.PaymentSettledUtc = Now;
            b.StripeSessionId = session[3..];   // the same session as the first booking's payment
        });
        Assert.Equal(RefundOutcome.Refunded, await shop.Refunds().HandleAsync(first, Token));
        await shop.Cancel().HandleAsync(CatalogData.Admin, other, CancelRule.Admin, null, Token);

        Assert.Equal(RefundOutcome.Failed, await shop.Refunds().HandleAsync(other, Token));

        var booking = await LoadAsync(shop, other);
        Assert.True(booking.NeedsReview);
        Assert.Null(booking.PaymentIntentId);
        Assert.Equal(1, shop.Gateway.RefundCreateCalls);
    }

    // ---- Due, notices, worker

    [Fact]
    public async Task Only_pending_refunds_whose_time_has_come_are_due_in_order_after_a_cursor()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var ids = new List<int>();
        for (var i = 0; i < 3; i++)
            ids.Add((await shop.CancelledAsync(BookingShop.Day10.AddDays(i * 4))).Id);
        await shop.SetAsync(ids[1], b => b.RefundNextTryUtc = Now.AddMinutes(5));

        Assert.Equal([ids[0], ids[2]], await shop.Refunds().DueAsync(0, 10, Token));
        Assert.Equal([ids[0]], await shop.Refunds().DueAsync(0, 1, Token));
        Assert.Equal([ids[2]], await shop.Refunds().DueAsync(ids[0], 10, Token));
    }

    [Fact]
    public async Task A_notice_only_makes_the_matching_pending_refund_due_and_the_content_is_never_trusted()
    {
        await using var shop = await PaymentShop.OpenAsync();
        shop.Gateway.NewRefundStatus = RefundStatus.Pending;
        var (id, intent) = await shop.CancelledAsync();
        var (other, _) = await shop.CancelledAsync(BookingShop.Day10.AddDays(5));
        await shop.Refunds().HandleAsync(id, Token);
        await shop.Refunds().HandleAsync(other, Token);
        var refundId = (await LoadAsync(shop, id)).RefundId!;
        var otherNext = (await LoadAsync(shop, other)).RefundNextTryUtc;
        Assert.Equal(Now.AddMinutes(1), (await LoadAsync(shop, id)).RefundNextTryUtc);

        Assert.Equal(0, await shop.Notice().HandleAsync("re_nobody", "pi_nobody", Token));
        Assert.Equal(0, await shop.Notice().HandleAsync(null, null, Token));
        Assert.Equal(1, await shop.Notice().HandleAsync(refundId, null, Token));
        Assert.Equal(Now, (await LoadAsync(shop, id)).RefundNextTryUtc);
        Assert.Equal(otherNext, (await LoadAsync(shop, other)).RefundNextTryUtc);

        // By payment: the other booking.
        Assert.Equal(1, await shop.Notice().HandleAsync(null, (await LoadAsync(shop, other)).PaymentIntentId, Token));
        Assert.Equal(Now, (await LoadAsync(shop, other)).RefundNextTryUtc);
        // Nothing but the due time changed: still Pending, and nothing was refunded by the notice.
        Assert.Equal(RefundState.Pending, (await LoadAsync(shop, id)).RefundState);
        Assert.Equal(2, shop.Gateway.RefundCreateCalls);
        Assert.NotNull(intent);
    }

    [Fact]
    public async Task A_notice_for_a_booking_that_is_not_pending_changes_nothing()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, intent) = await shop.CancelledAsync();
        await shop.Refunds().HandleAsync(id, Token);
        var before = await LoadAsync(shop, id);

        Assert.Equal(0, await shop.Notice().HandleAsync(before.RefundId, intent, Token));

        Assert.Equal(before.RowVersion, (await LoadAsync(shop, id)).RowVersion);
    }

    [Fact]
    public async Task Paid_for_the_wrong_amount_or_currency_is_flagged_for_an_admin_once()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);
        Assert.True(shop.Gateway.Pay(session));
        shop.Gateway.Rewrite = s => s with { AmountTotalCents = 999 };

        Assert.Equal(ProcessOutcome.Rejected, (await shop.Process().HandleAsync(session, Token)).Outcome);
        var first = await LoadAsync(shop, id);
        Assert.True(first.NeedsReview);
        Assert.Contains(session, first.ReviewNote);
        Assert.Contains("amount", first.ReviewNote);
        Assert.Equal(BookingStatus.Pending, first.Status);

        shop.Gateway.Rewrite = s => s with { Currency = "eur" };
        await shop.Process().HandleAsync(session, Token);
        var second = await LoadAsync(shop, id);
        Assert.Equal(first.ReviewNote, second.ReviewNote);
        Assert.Equal(first.RowVersion, second.RowVersion);
    }

    [Fact]
    public async Task Rejections_that_name_no_known_booking_or_a_legacy_booking_flag_nothing()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);
        var (legacy, legacySession) = await shop.BookingAsync(BookingStatus.Confirmed, checkIn: BookingShop.Day10.AddDays(10));
        await shop.SetAsync(legacy, b => { b.LegacyIsPaid = true; b.PaymentSettledUtc = Now; });
        Assert.True(shop.Gateway.Pay(session));
        Assert.True(shop.Gateway.Pay(legacySession));

        shop.Gateway.Rewrite = s => s with { BookingId = s.Id == session ? id + 500 : legacy, AmountTotalCents = 1 };
        await shop.Process().HandleAsync(session, Token);
        await shop.Process().HandleAsync(legacySession, Token);

        Assert.False((await LoadAsync(shop, id)).NeedsReview);
        Assert.False((await LoadAsync(shop, legacy)).NeedsReview);
    }
}
