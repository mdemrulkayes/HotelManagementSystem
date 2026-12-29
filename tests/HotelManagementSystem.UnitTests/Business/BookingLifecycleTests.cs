using Business.Shared;
using Common.Contracts.Shared;
using DataAccess.Data;
using BookingStatus = DataAccess.Data.BookingStatus;
using RefundState = DataAccess.Data.RefundState;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>Check in, check out, cancel and retry a refund on a real SQL Server (S2-02, S2-04, RF-01, RF-03).</summary>
public sealed class BookingLifecycleTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly DateOnly Today = new(2026, 6, 15);

    private enum Act { CheckIn, CheckOut, Cancel, Retry }

    private static Task Run(LifecycleShop shop, Act act, int id, string version) => act switch
    {
        Act.CheckIn => shop.CheckIn().HandleAsync(LifecycleShop.Admin, id, version, Token),
        Act.CheckOut => shop.CheckOut().HandleAsync(LifecycleShop.Admin, id, version, Token),
        Act.Cancel => shop.Cancel().HandleAsync(LifecycleShop.Admin, id, CancelRule.Admin, version, Token),
        _ => shop.Retry().HandleAsync(LifecycleShop.Admin, id, version, Token),
    };

    private static bool Expected(Act act, BookingStatus status, RefundState refund) => act switch
    {
        Act.CheckIn => status == BookingStatus.Confirmed,
        Act.CheckOut => status == BookingStatus.CheckedIn,
        Act.Cancel => status == BookingStatus.Confirmed,
        _ => refund == RefundState.Failed,
    };

    [Fact]
    public async Task Every_status_against_every_action_succeeds_only_where_the_rules_allow_it_and_refuses_with_a_reason()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        foreach (var status in Enum.GetValues<BookingStatus>())
        foreach (var refund in new[] { RefundState.None, RefundState.Failed })
        foreach (var act in Enum.GetValues<Act>())
        {
            // Arrival today, so check-in is open when the status allows it.
            var id = await shop.AddAsync(status, checkIn: Today, refund: refund);
            var version = await shop.VersionAsync(id);
            var before = await shop.LoadAsync(id);
            var label = $"{status} / {refund} / {act}";

            if (Expected(act, status, refund))
            {
                await Run(shop, act, id, version);
                var after = await shop.LoadAsync(id);
                Assert.True(after.StatusChanges.Count == 1, label);
                var change = after.StatusChanges.Single();
                Assert.Equal(LifecycleShop.Admin.UserId, change.ActorUserId);
                Assert.Equal(BookingShop.Now.UtcDateTime, change.AtUtc);
                Assert.NotEqual((before.Status, before.RefundState), (after.Status, after.RefundState));
            }
            else
            {
                var refused = await Assert.ThrowsAsync<AppException>(() => Run(shop, act, id, version));
                Assert.True(refused.Code == ErrorCodes.NotAllowed, label);
                Assert.False(string.IsNullOrWhiteSpace(refused.Message), label);
                Assert.Equal(before.Status.ToContract(), refused.CurrentStatus);
                var after = await shop.LoadAsync(id);
                Assert.Equal((before.Status, before.RefundState), (after.Status, after.RefundState));
                Assert.Empty(after.StatusChanges);
            }
        }
    }

    [Fact]
    public async Task Check_in_opens_on_the_arrival_date_of_the_hotel_and_closes_at_departure()
    {
        // 20:00 UTC on 15 June is already the 16th in Auckland and still the 15th in Pago Pago.
        await using var auckland = await LifecycleShop.OpenAsync("Pacific/Auckland");
        var early = await auckland.AddAsync(checkIn: new DateOnly(2026, 6, 17));
        var open = await auckland.AddAsync(checkIn: new DateOnly(2026, 6, 16));
        var over = await auckland.AddAsync(checkIn: new DateOnly(2026, 6, 14), nights: 2);

        var refused = await Assert.ThrowsAsync<AppException>(() =>
            auckland.CheckIn().HandleAsync(LifecycleShop.Admin, early, auckland.VersionAsync(early).Result, Token));
        Assert.Contains("17 Jun 2026", refused.Message);
        await auckland.CheckIn().HandleAsync(LifecycleShop.Admin, open, await auckland.VersionAsync(open), Token);
        Assert.Equal(BookingStatus.CheckedIn, (await auckland.LoadAsync(open)).Status);
        Assert.Equal(ErrorCodes.NotAllowed, (await Assert.ThrowsAsync<AppException>(async () =>
            await auckland.CheckIn().HandleAsync(LifecycleShop.Admin, over, await auckland.VersionAsync(over), Token))).Code);

        await using var samoa = await LifecycleShop.OpenAsync("Pacific/Pago_Pago");
        var sixteenth = await samoa.AddAsync(checkIn: new DateOnly(2026, 6, 16));
        await Assert.ThrowsAsync<AppException>(async () =>
            await samoa.CheckIn().HandleAsync(LifecycleShop.Admin, sixteenth, await samoa.VersionAsync(sixteenth), Token));
    }

    [Fact]
    public async Task An_admin_cancels_at_any_time_and_a_paid_booking_starts_its_refund_in_the_same_save()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        // Arrival tomorrow, window 2 days: the guest could no longer cancel, an admin still can.
        var id = await shop.AddAsync(checkIn: Today.AddDays(1));

        await shop.Cancel().HandleAsync(LifecycleShop.Admin, id, CancelRule.Admin, await shop.VersionAsync(id), Token);

        var stored = await shop.LoadAsync(id);
        Assert.Equal((BookingStatus.Cancelled, RefundState.Pending), (stored.Status, stored.RefundState));
        Assert.Equal(BookingShop.Now.UtcDateTime, stored.RefundNextTryUtc);
        var change = Assert.Single(stored.StatusChanges);
        Assert.Equal((BookingStatus.Cancelled, RefundState.Pending), (change.Status, change.RefundState));
        Assert.Equal(LifecycleShop.Admin.UserId, change.ActorUserId);
    }

    [Fact]
    public async Task A_booking_with_no_payment_is_cancelled_without_a_refund_and_a_migrated_paid_one_starts_one()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var unpaid = await shop.AddAsync(paid: false);
        var migrated = await shop.AddMigratedAsync(BookingShop.Ann);

        await shop.Cancel().HandleAsync(LifecycleShop.Admin, unpaid, CancelRule.Admin, null, Token);
        await shop.Cancel().HandleAsync(LifecycleShop.Admin, migrated, CancelRule.Admin, null, Token);

        Assert.Equal((BookingStatus.Cancelled, RefundState.None), ((await shop.LoadAsync(unpaid)).Status, (await shop.LoadAsync(unpaid)).RefundState));
        var stored = await shop.LoadAsync(migrated);
        Assert.Equal((BookingStatus.Cancelled, RefundState.Pending), (stored.Status, stored.RefundState));
    }

    [Fact]
    public async Task Only_an_admin_may_use_the_admin_actions_and_a_developer_is_refused()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync(checkIn: Today);
        var version = await shop.VersionAsync(id);

        foreach (var who in new[] { LifecycleShop.Developer, BookingShop.Ann })
        {
            Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(() => shop.CheckIn().HandleAsync(who, id, version, Token))).Code);
            Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(() => shop.CheckOut().HandleAsync(who, id, version, Token))).Code);
            Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(() => shop.Retry().HandleAsync(who, id, version, Token))).Code);
            Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<AppException>(() =>
                shop.Cancel().HandleAsync(who, id, CancelRule.Admin, version, Token))).Code);
        }

        Assert.Equal(BookingStatus.Confirmed, (await shop.LoadAsync(id)).Status);
    }

    [Fact]
    public async Task Two_admins_acting_on_the_same_version_at_once_one_wins_and_the_other_is_told_the_status_changed()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        for (var round = 0; round < 5; round++)
        {
            var id = await shop.AddAsync(checkIn: Today);
            var version = await shop.VersionAsync(id);

            var results = await Task.WhenAll(
                Attempt(shop.CheckIn().HandleAsync(LifecycleShop.Admin, id, version, Token)),
                Attempt(shop.Cancel().HandleAsync(LifecycleShop.Admin, id, CancelRule.Admin, version, Token)));

            Assert.Single(results, r => r is null);
            var loser = Assert.Single(results, r => r is not null)!;
            Assert.Equal(ErrorCodes.StatusChanged, loser.Code);
            var stored = await shop.LoadAsync(id);
            Assert.Single(stored.StatusChanges);
            Assert.Equal(stored.Status.ToString(), loser.CurrentStatus.ToString());
        }
    }

    private static async Task<AppException?> Attempt(Task action)
    {
        try
        {
            await action;
            return null;
        }
        catch (AppException e)
        {
            return e;
        }
    }

    [Fact]
    public async Task A_change_that_lands_between_reading_and_saving_is_a_status_changed_and_the_late_change_is_kept()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync(checkIn: Today);
        // The other person checks in after the cancel has read the booking and before it saves.
        var other = new BeforeSave(() => shop.CheckIn().HandleAsync(LifecycleShop.Admin, id, shop.VersionAsync(id).Result, Token));

        var lost = await Assert.ThrowsAsync<AppException>(() =>
            shop.Cancel(other).HandleAsync(LifecycleShop.Admin, id, CancelRule.Admin, null, Token));

        Assert.Equal(ErrorCodes.StatusChanged, lost.Code);
        Assert.Equal(Common.Contracts.Bookings.BookingStatus.CheckedIn, lost.CurrentStatus);
        var stored = await shop.LoadAsync(id);
        Assert.Equal((BookingStatus.CheckedIn, RefundState.None), (stored.Status, stored.RefundState));
        Assert.Single(stored.StatusChanges);
    }

    [Fact]
    public async Task A_cancel_that_races_a_payment_being_recorded_loses_cleanly_and_the_next_try_starts_the_refund()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        // Confirmed, but the payment is only being written (a late webhook or a re-check) while the cancel runs.
        var id = await shop.AddAsync(paid: false);
        var payment = new BeforeSave(() => shop.SetAsync(id, b =>
        {
            b.PaymentIntentId = "pi_late";
            b.PaymentReceivedUtc = BookingShop.Now.UtcDateTime;
        }));

        var lost = await Assert.ThrowsAsync<AppException>(() =>
            shop.Cancel(payment).HandleAsync(LifecycleShop.Admin, id, CancelRule.Admin, null, Token));

        Assert.Equal(ErrorCodes.StatusChanged, lost.Code);
        var between = await shop.LoadAsync(id);
        Assert.Equal((BookingStatus.Confirmed, RefundState.None), (between.Status, between.RefundState));

        // Nothing was cancelled without the refund the payment calls for.
        await shop.Cancel().HandleAsync(LifecycleShop.Admin, id, CancelRule.Admin, null, Token);
        var stored = await shop.LoadAsync(id);
        Assert.Equal((BookingStatus.Cancelled, RefundState.Pending), (stored.Status, stored.RefundState));
        Assert.Single(stored.StatusChanges);
    }

    [Fact]
    public async Task A_cancel_of_a_booking_still_waiting_for_its_payment_is_refused()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync(BookingStatus.Pending);

        var refused = await Assert.ThrowsAsync<AppException>(() =>
            shop.Cancel().HandleAsync(BookingShop.Ann, id, CancelRule.Owner, null, Token));

        Assert.Equal(ErrorCodes.NotAllowed, refused.Code);
        Assert.Equal(BookingStatus.Pending, (await shop.LoadAsync(id)).Status);
    }

    [Fact]
    public async Task Retrying_a_failed_refund_returns_it_to_pending_with_a_new_attempt_and_forgets_the_old_refund()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync(BookingStatus.Cancelled, refund: RefundState.Failed, tweak: b =>
        {
            b.RefundId = "re_old";
            b.RefundFailureReason = "Card closed";
            b.RefundAttempt = 1;
            b.RefundTries = 3;
        });

        await shop.Retry().HandleAsync(LifecycleShop.Admin, id, await shop.VersionAsync(id), Token);

        var stored = await shop.LoadAsync(id);
        Assert.Equal(RefundState.Pending, stored.RefundState);
        Assert.Equal(BookingStatus.Cancelled, stored.Status);
        Assert.Null(stored.RefundId);
        Assert.Null(stored.RefundFailureReason);
        Assert.Equal((2, 0), (stored.RefundAttempt, stored.RefundTries));
        Assert.Equal(BookingShop.Now.UtcDateTime, stored.RefundNextTryUtc);
        var change = Assert.Single(stored.StatusChanges);
        Assert.Equal((null, RefundState.Pending), (change.Status, change.RefundState));
    }

    [Fact]
    public async Task Two_retries_of_one_failed_refund_start_it_only_once()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync(BookingStatus.Cancelled, refund: RefundState.Failed);
        var version = await shop.VersionAsync(id);

        var results = await Task.WhenAll(
            Attempt(shop.Retry().HandleAsync(LifecycleShop.Admin, id, version, Token)),
            Attempt(shop.Retry().HandleAsync(LifecycleShop.Admin, id, version, Token)));

        Assert.Single(results, r => r is null);
        Assert.Equal(ErrorCodes.StatusChanged, results.Single(r => r is not null)!.Code);
        var stored = await shop.LoadAsync(id);
        Assert.Equal(1, stored.RefundAttempt);
        Assert.Single(stored.StatusChanges);
    }

    [Fact]
    public async Task A_stale_or_unreadable_version_changes_nothing()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await shop.AddAsync(checkIn: Today);
        var stale = await shop.VersionAsync(id);
        await shop.SetAsync(id, b => b.ReviewNote = "touched");

        var lost = await Assert.ThrowsAsync<AppException>(() => shop.CheckIn().HandleAsync(LifecycleShop.Admin, id, stale, Token));
        var junk = await Assert.ThrowsAsync<AppException>(() => shop.CheckIn().HandleAsync(LifecycleShop.Admin, id, "not-a-version", Token));

        Assert.Equal(ErrorCodes.StatusChanged, lost.Code);
        Assert.Equal(ErrorCodes.NotAllowed, junk.Code);
        Assert.Equal(BookingStatus.Confirmed, (await shop.LoadAsync(id)).Status);
    }

    [Fact]
    public async Task A_missing_booking_is_not_found()
    {
        await using var shop = await LifecycleShop.OpenAsync();

        Assert.Equal(ErrorCodes.NotFound, (await Assert.ThrowsAsync<AppException>(() =>
            shop.CheckIn().HandleAsync(LifecycleShop.Admin, 999, "AAAA", Token))).Code);
    }

    [Fact]
    public void A_cancellation_never_calls_a_payment_provider()
    {
        // The use case has no gateway to call: it is built from the database and the clock only (RF-01, architecture 6.6).
        var constructor = typeof(global::Business.Bookings.CancelBooking).GetConstructors().Single();
        Assert.DoesNotContain(constructor.GetParameters(), p => p.ParameterType.FullName!.Contains("Payments"));
    }
}
