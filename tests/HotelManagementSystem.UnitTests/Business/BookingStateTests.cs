using Business.Shared;
using Common.Contracts.Shared;
using DataAccess.Data;
using BookingStatus = DataAccess.Data.BookingStatus;
using Contract = Common.Contracts.Bookings;
using RefundState = DataAccess.Data.RefundState;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>The rules of <see cref="BookingRules"/> that need no database.</summary>
public sealed class BookingStateTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 20, 0, 0, DateTimeKind.Utc);
    private static readonly ChangedBy Ann = new("ann", "Ann");

    private static Booking Make(BookingStatus status, bool paid = false) => new()
    {
        Id = 7, Status = status, CheckIn = new DateOnly(2026, 7, 10), CheckOut = new DateOnly(2026, 7, 12),
        CancellationWindowDays = 2, PaymentReceivedUtc = paid ? Now : null,
    };

    [Theory]
    [InlineData(BookingStatus.Pending, BookingStatus.Confirmed)]
    [InlineData(BookingStatus.Pending, BookingStatus.Expired)]
    [InlineData(BookingStatus.Expired, BookingStatus.Confirmed)]
    [InlineData(BookingStatus.Confirmed, BookingStatus.CheckedIn)]
    [InlineData(BookingStatus.Confirmed, BookingStatus.Cancelled)]
    [InlineData(BookingStatus.CheckedIn, BookingStatus.CheckedOut)]
    public void A_permitted_change_is_made_and_written_to_the_history(BookingStatus from, BookingStatus to)
    {
        var booking = Make(from);

        Change(booking, to);

        Assert.Equal(to, booking.Status);
        var row = Assert.Single(booking.StatusChanges);
        Assert.Equal((to, null, Now, "ann", "Ann"), (row.Status, row.RefundState, row.AtUtc, row.ActorUserId, row.ActorName));
    }

    [Fact]
    public void Every_other_change_is_refused_with_the_current_status_and_changes_nothing()
    {
        var all = Enum.GetValues<BookingStatus>().Where(s => s != BookingStatus.Unmapped).ToArray();
        var allowed = new[]
        {
            (BookingStatus.Pending, BookingStatus.Confirmed), (BookingStatus.Pending, BookingStatus.Expired),
            (BookingStatus.Expired, BookingStatus.Confirmed), (BookingStatus.Confirmed, BookingStatus.CheckedIn),
            (BookingStatus.Confirmed, BookingStatus.Cancelled), (BookingStatus.CheckedIn, BookingStatus.CheckedOut),
        };

        foreach (var from in all)
            foreach (var to in all.Where(t => t != BookingStatus.Pending && !allowed.Contains((from, t))))
            {
                var booking = Make(from);
                var failure = Assert.Throws<AppException>(() => Change(booking, to));

                Assert.Equal(ErrorCodes.StatusChanged, failure.Code);
                Assert.Equal(from.ToContract(), failure.CurrentStatus);
                Assert.Equal(from, booking.Status);
                Assert.Empty(booking.StatusChanges);
            }
    }

    private static void Change(Booking booking, BookingStatus to)
    {
        switch (to)
        {
            case BookingStatus.Confirmed: BookingRules.Confirm(booking, Now, Ann); break;
            case BookingStatus.Expired: BookingRules.Expire(booking, Now, Ann, settle: false); break;
            case BookingStatus.CheckedIn: BookingRules.CheckIn(booking, Now, Ann); break;
            case BookingStatus.CheckedOut: BookingRules.CheckOut(booking, Now, Ann); break;
            case BookingStatus.Cancelled: BookingRules.Cancel(booking, Now, Ann); break;
            default: BookingRules.StartHold("u", "n", null, 1, default, default, 1, default, 2, Now, Ann); break;
        }
    }

    [Fact]
    public void A_new_hold_fixes_the_amounts_and_writes_the_first_history_row()
    {
        var price = BookingRules.Price(120.50m, 3, 10);

        var booking = BookingRules.StartHold("ann", "Ann", "a@x.test", 4, new DateOnly(2026, 7, 10),
            new DateOnly(2026, 7, 13), 2, price, 5, Now, ChangedBy.Person(CatalogData.Person("ann", "User")));

        Assert.Equal((BookingStatus.Pending, Now.AddMinutes(30), Now), (booking.Status, booking.HoldExpiresUtc, booking.CreatedUtc));
        Assert.Equal((120.50m, 10m, 361.50m, 36.15m, 397.65m, 5),
            (booking.NightlyRate, booking.TaxPercent, booking.Subtotal, booking.Tax, booking.Total, booking.CancellationWindowDays));
        Assert.Equal(BookingStatus.Pending, Assert.Single(booking.StatusChanges).Status);
        Assert.Equal(RefundState.None, booking.RefundState);
    }

    [Fact]
    public void Expiring_with_settlement_settles_and_clears_the_address_but_without_it_does_not()
    {
        var open = Make(BookingStatus.Pending);
        open.CheckoutUrl = "https://pay";
        var settled = Make(BookingStatus.Pending);
        settled.CheckoutUrl = "https://pay";

        BookingRules.Expire(open, Now, ChangedBy.System, settle: false);
        BookingRules.Expire(settled, Now, ChangedBy.System, settle: true);

        Assert.Null(open.PaymentSettledUtc);
        Assert.Equal(Now, settled.PaymentSettledUtc);
        Assert.Null(settled.CheckoutUrl);
        Assert.Equal("System", Assert.Single(open.StatusChanges).ActorName);
        Assert.Null(Assert.Single(open.StatusChanges).ActorUserId);
    }

    [Theory]
    [InlineData(true, null, RefundState.Pending)]
    [InlineData(false, null, RefundState.None)]
    [InlineData(false, true, RefundState.Pending)]   // a migrated paid booking counts
    public void Cancelling_a_paid_booking_starts_a_refund_in_the_same_change(bool paid, bool? legacy, RefundState expected)
    {
        var booking = Make(BookingStatus.Confirmed, paid);
        booking.LegacyIsPaid = legacy;

        BookingRules.Cancel(booking, Now, Ann);

        Assert.Equal((BookingStatus.Cancelled, expected), (booking.Status, booking.RefundState));
        var row = Assert.Single(booking.StatusChanges);
        Assert.Equal(expected == RefundState.Pending ? RefundState.Pending : null, row.RefundState);
    }

    [Fact]
    public void A_payment_that_cannot_be_honoured_expires_the_booking_with_a_refund_pending_in_one_row()
    {
        var pending = Make(BookingStatus.Pending, paid: true);
        var expired = Make(BookingStatus.Expired, paid: true);

        BookingRules.ExpireForRefund(pending, Now, ChangedBy.System);
        BookingRules.ExpireForRefund(expired, Now, ChangedBy.System);

        Assert.Equal((BookingStatus.Expired, RefundState.Pending, Now), (pending.Status, pending.RefundState, pending.RefundNextTryUtc));
        var row = Assert.Single(pending.StatusChanges);
        Assert.Equal((BookingStatus.Expired, RefundState.Pending), (row.Status, row.RefundState));
        Assert.Null(Assert.Single(expired.StatusChanges).Status);
        Assert.Throws<AppException>(() => BookingRules.ExpireForRefund(expired, Now, ChangedBy.System));
    }

    [Fact]
    public void A_refund_goes_pending_then_refunded_or_failed_and_a_failed_one_is_retried_with_a_new_attempt()
    {
        var booking = Make(BookingStatus.Confirmed, paid: true);
        BookingRules.Cancel(booking, Now, Ann);
        booking.RefundId = "re_1";

        BookingRules.MarkRefundFailed(booking, new string('x', 900), Now, ChangedBy.System);
        Assert.Equal((RefundState.Failed, 500), (booking.RefundState, booking.RefundFailureReason!.Length));
        Assert.Throws<AppException>(() => BookingRules.MarkRefunded(booking, Now, ChangedBy.System));

        BookingRules.RetryRefund(booking, Now, Ann);
        Assert.Equal((RefundState.Pending, 1, null, null), (booking.RefundState, booking.RefundAttempt, booking.RefundId, booking.RefundFailureReason));
        Assert.Throws<AppException>(() => BookingRules.RetryRefund(booking, Now, Ann));

        BookingRules.MarkRefunded(booking, Now, ChangedBy.System);
        Assert.Equal(RefundState.Refunded, booking.RefundState);
        Assert.Equal(4, booking.StatusChanges.Count);
    }

    [Fact]
    public void An_unpaid_booking_has_no_refund_to_retry_or_finish()
    {
        var booking = Make(BookingStatus.Cancelled);

        Assert.Throws<AppException>(() => BookingRules.MarkRefunded(booking, Now, ChangedBy.System));
        Assert.False(BookingRules.CanRetryRefund(booking).Allowed);
    }

    [Theory]
    [InlineData("2026-07-08", true)]    // the last day: check-in minus the window
    [InlineData("2026-07-09", false)]
    [InlineData("2026-06-01", true)]
    public void The_owner_cancels_up_to_check_in_minus_the_window(string today, bool allowed)
    {
        var state = BookingRules.CanCancel(Make(BookingStatus.Confirmed), DateOnly.Parse(today), CancelRule.Owner);

        Assert.Equal(allowed, state.Allowed);
        Assert.Equal(allowed, state.BlockedReason is null);
        if (!allowed)
            Assert.Contains("8 Jul 2026", state.BlockedReason);
    }

    [Fact]
    public void An_admin_cancels_a_confirmed_booking_at_any_time_but_only_a_confirmed_one()
    {
        var late = new DateOnly(2026, 7, 11);

        Assert.True(BookingRules.CanCancel(Make(BookingStatus.Confirmed), late, CancelRule.Admin).Allowed);
        foreach (var status in new[] { BookingStatus.Pending, BookingStatus.CheckedIn, BookingStatus.CheckedOut, BookingStatus.Cancelled, BookingStatus.Expired })
        {
            Assert.False(BookingRules.CanCancel(Make(status), late, CancelRule.Admin).Allowed);
            Assert.False(BookingRules.CanCancel(Make(status), late, CancelRule.Owner).Allowed);
        }
    }

    [Theory]
    [InlineData("2026-07-09", false)]
    [InlineData("2026-07-10", true)]
    [InlineData("2026-07-11", true)]
    [InlineData("2026-07-12", false)]
    public void Check_in_is_from_the_arrival_date_until_the_day_before_departure(string today, bool allowed)
    {
        var state = BookingRules.CanCheckIn(Make(BookingStatus.Confirmed), DateOnly.Parse(today));

        Assert.Equal(allowed, state.Allowed);
        Assert.Equal(allowed, state.BlockedReason is null);
        Assert.False(BookingRules.CanCheckIn(Make(BookingStatus.Pending), DateOnly.Parse(today)).Allowed);
    }

    [Fact]
    public void Check_out_needs_a_checked_in_booking_and_actions_gather_all_four()
    {
        var booking = Make(BookingStatus.CheckedIn);
        booking.RefundState = RefundState.Failed;

        var actions = BookingRules.Actions(booking, new DateOnly(2026, 7, 11), CancelRule.Admin);

        Assert.True(actions.CheckOut.Allowed);
        Assert.True(actions.RetryRefund.Allowed);
        Assert.False(actions.CheckIn.Allowed);
        Assert.False(actions.Cancel.Allowed);
        Assert.False(BookingRules.CanCheckOut(Make(BookingStatus.Confirmed)).Allowed);
    }

    [Fact]
    public void Blocks_is_the_one_overlap_rule_with_same_day_turnover_and_a_live_hold_only()
    {
        var blocks = BookingRules.Blocks(new DateOnly(2026, 7, 10), new DateOnly(2026, 7, 13), Now).Compile();
        Booking At(int from, int to, BookingStatus s, DateTime? hold = null) => new()
        {
            Status = s, CheckIn = new DateOnly(2026, 7, from), CheckOut = new DateOnly(2026, 7, to), HoldExpiresUtc = hold,
        };

        Assert.True(blocks(At(10, 13, BookingStatus.Confirmed)));
        Assert.True(blocks(At(12, 20, BookingStatus.CheckedIn)));
        Assert.True(blocks(At(1, 11, BookingStatus.Confirmed)));
        Assert.True(blocks(At(11, 12, BookingStatus.Confirmed)));
        Assert.False(blocks(At(13, 15, BookingStatus.Confirmed)));
        Assert.False(blocks(At(8, 10, BookingStatus.Confirmed)));
        Assert.True(blocks(At(10, 13, BookingStatus.Pending, Now.AddTicks(1))));
        Assert.False(blocks(At(10, 13, BookingStatus.Pending, Now)));
        Assert.False(blocks(At(10, 13, BookingStatus.Pending)));
        Assert.False(blocks(At(10, 13, BookingStatus.Expired, Now.AddHours(1))));
    }

    [Fact]
    public void Paid_means_verified_or_legacy_paid_and_the_shown_status_expires_a_lapsed_hold()
    {
        var verified = Make(BookingStatus.Confirmed, paid: true);
        var legacy = Make(BookingStatus.Confirmed);
        legacy.LegacyIsPaid = true;
        var hold = Make(BookingStatus.Pending);
        hold.HoldExpiresUtc = Now.AddMinutes(1);

        Assert.True(BookingRules.IsPaid(verified));
        Assert.True(BookingRules.IsPaid(legacy));
        Assert.False(BookingRules.IsPaid(Make(BookingStatus.Confirmed)));
        Assert.Equal(Contract.BookingStatus.Pending, BookingRules.ShownStatus(hold, Now));
        Assert.Equal(Contract.BookingStatus.Expired, BookingRules.ShownStatus(hold, Now.AddMinutes(1)));
        Assert.Equal(Contract.BookingStatus.Confirmed, BookingRules.ShownStatus(verified, Now));
    }

    [Fact]
    public void Money_in_cents_and_the_reference_have_one_format()
    {
        Assert.Equal(39765, BookingRules.ToCents(397.65m));
        Assert.Equal(32247, BookingRules.ToCents(322.47m));
        Assert.Equal("HB-000042", BookingRules.Reference(42));
        Assert.Equal(0, BookingRules.Nights(new DateOnly(2026, 7, 2), new DateOnly(2026, 7, 1)));
    }

    [Fact]
    public void A_stay_check_names_each_wrong_field_once_with_a_message()
    {
        var errors = new FieldErrors();

        BookingRules.CheckStay(errors, new DateOnly(2026, 6, 14), new DateOnly(2026, 6, 14), 5, new DateOnly(2026, 6, 15), 2);

        var failure = Assert.Throws<AppException>(errors.ThrowIfAny);
        Assert.Equal(["checkIn", "checkOut", "guests"], failure.Errors!.Keys.Order());
        Assert.Contains("past", failure.Errors["checkIn"][0]);
    }
}
