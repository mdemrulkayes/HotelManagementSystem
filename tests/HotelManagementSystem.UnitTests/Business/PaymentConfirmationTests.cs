using Business.Payments;
using Business.Shared;
using Common.Contracts.Shared;
using DataAccess.Data;
using BookingStatus = DataAccess.Data.BookingStatus;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>
/// Architecture 6.4 against a real SQL Server. The old checkout confirmed without an overlap test and from any status;
/// these tests pin what the only confirming code does for every status and every kind of wrong payment.
/// </summary>
public sealed class PaymentConfirmationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static readonly DateOnly Day = BookingShop.Day10;

    private static async Task<ProcessResult> PayAndProcessAsync(PaymentShop shop, string session)
    {
        Assert.True(shop.Gateway.Pay(session));
        return await shop.Process().HandleAsync(session, Token);
    }

    [Fact]
    public async Task A_live_hold_with_free_dates_is_confirmed_once_with_one_history_row()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);

        var result = await PayAndProcessAsync(shop, session);

        Assert.Equal(ProcessOutcome.Confirmed, result.Outcome);
        var booking = await shop.Shop.LoadAsync(id);
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.NotNull(booking.PaymentReceivedUtc);
        Assert.NotNull(booking.PaymentSettledUtc);
        Assert.Equal($"pi_{session}", booking.PaymentIntentId);
        Assert.Null(booking.CheckoutUrl);
        Assert.Equal(RefundState.None, booking.RefundState);
        var row = Assert.Single(booking.StatusChanges);
        Assert.Equal(BookingStatus.Confirmed, row.Status);

        // The same notice again changes nothing.
        Assert.Equal(ProcessOutcome.AlreadyProcessed, (await shop.Process().HandleAsync(session, Token)).Outcome);
        Assert.Single((await shop.Shop.LoadAsync(id)).StatusChanges);
    }

    [Theory]
    [InlineData(BookingStatus.Pending, true, false)]    // lapsed hold, dates free
    [InlineData(BookingStatus.Expired, true, false)]    // late payment, dates free
    [InlineData(BookingStatus.Pending, false, true)]    // lapsed hold, dates taken
    [InlineData(BookingStatus.Expired, false, true)]    // late payment, dates taken
    public async Task A_lapsed_hold_or_expired_booking_is_confirmed_only_when_its_dates_are_free(BookingStatus status,
        bool free, bool refund)
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(status, status == BookingStatus.Pending ? PaymentShop.Lapsed : null);
        if (!free)
            await shop.Shop.InsertAsync(BookingShop.Bob, Day.AddDays(1), Day.AddDays(3), BookingStatus.Confirmed);

        var result = await PayAndProcessAsync(shop, session);

        var booking = await shop.Shop.LoadAsync(id);
        Assert.NotNull(booking.PaymentReceivedUtc);
        if (refund)
        {
            Assert.Equal(ProcessOutcome.Refunding, result.Outcome);
            Assert.Equal(BookingStatus.Expired, booking.Status);
            Assert.Equal(RefundState.Pending, booking.RefundState);
            Assert.NotNull(booking.RefundNextTryUtc);
            Assert.Single(booking.StatusChanges);
        }
        else
        {
            Assert.Equal(ProcessOutcome.Confirmed, result.Outcome);
            Assert.Equal(BookingStatus.Confirmed, booking.Status);
            Assert.Equal(RefundState.None, booking.RefundState);
        }
    }

    [Fact]
    public async Task A_live_hold_whose_dates_were_taken_by_another_booking_is_not_confirmed()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);
        var other = await shop.Shop.InsertAsync(BookingShop.Bob, Day, Day.AddDays(2), BookingStatus.CheckedIn);

        var result = await PayAndProcessAsync(shop, session);

        Assert.Equal(ProcessOutcome.Refunding, result.Outcome);
        var booking = await shop.Shop.LoadAsync(id);
        Assert.Equal((BookingStatus.Expired, RefundState.Pending), (booking.Status, booking.RefundState));
        Assert.Equal(BookingStatus.CheckedIn, (await shop.Shop.LoadAsync(other)).Status);
    }

    [Fact]
    public async Task Same_day_turnover_does_not_count_as_an_overlap()
    {
        await using var shop = await PaymentShop.OpenAsync();
        await shop.Shop.InsertAsync(BookingShop.Bob, Day.AddDays(-2), Day, BookingStatus.Confirmed);
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);

        Assert.Equal(ProcessOutcome.Confirmed, (await PayAndProcessAsync(shop, session)).Outcome);
        Assert.Equal(BookingStatus.Confirmed, (await shop.Shop.LoadAsync(id)).Status);
    }

    [Theory]
    [InlineData("checkin-past")]
    [InlineData("room-inactive")]
    [InlineData("hotel-inactive")]
    [InlineData("room-deleted")]
    public async Task A_late_payment_is_refunded_when_the_stay_can_no_longer_be_honoured(string reason)
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Expired);
        await using (var db = shop.Shop.Database.Context())
        {
            switch (reason)
            {
                case "checkin-past":
                    shop.Shop.Clock.Set(new DateTimeOffset(Day.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));
                    break;
                case "room-inactive":
                    db.HotelRooms.Single(r => r.Id == shop.Shop.Room.Id).IsActive = false;
                    break;
                case "room-deleted":
                    db.HotelRooms.Single(r => r.Id == shop.Shop.Room.Id).IsDeleted = true;
                    break;
                default:
                    db.Hotels.Single(h => h.Id == shop.Shop.Hotel.Id).IsActive = false;
                    break;
            }

            await db.SaveChangesAsync(Token);
        }

        Assert.Equal(ProcessOutcome.Refunding, (await PayAndProcessAsync(shop, session)).Outcome);
        var booking = await shop.Shop.LoadAsync(id);
        Assert.Equal((BookingStatus.Expired, RefundState.Pending), (booking.Status, booking.RefundState));
    }

    [Theory]
    [InlineData(BookingStatus.Confirmed)]
    [InlineData(BookingStatus.CheckedIn)]
    [InlineData(BookingStatus.CheckedOut)]
    public async Task A_booking_that_already_stands_keeps_its_status_and_gets_no_second_confirmation(BookingStatus status)
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(status);

        var result = await PayAndProcessAsync(shop, session);

        Assert.Equal(ProcessOutcome.AlreadyProcessed, result.Outcome);
        var booking = await shop.Shop.LoadAsync(id);
        Assert.Equal((status, RefundState.None), (booking.Status, booking.RefundState));
        Assert.Empty(booking.StatusChanges);
    }

    [Fact]
    public async Task Money_for_a_cancelled_booking_starts_a_refund_and_keeps_it_cancelled()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Cancelled);

        Assert.Equal(ProcessOutcome.Refunding, (await PayAndProcessAsync(shop, session)).Outcome);

        var booking = await shop.Shop.LoadAsync(id);
        Assert.Equal((BookingStatus.Cancelled, RefundState.Pending), (booking.Status, booking.RefundState));
        Assert.Single(booking.StatusChanges);
    }

    public enum Wrong { Amount, Currency, UnknownBooking, NoBooking, Unpaid }

    [Theory]
    [InlineData(Wrong.Amount)]
    [InlineData(Wrong.Currency)]
    [InlineData(Wrong.UnknownBooking)]
    [InlineData(Wrong.NoBooking)]
    [InlineData(Wrong.Unpaid)]
    public async Task A_session_that_does_not_match_confirms_nothing(Wrong wrong)
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);
        Assert.True(shop.Gateway.Pay(session));
        shop.Gateway.Rewrite = s => wrong switch
        {
            Wrong.Amount => s with { AmountTotalCents = 10999 },
            Wrong.Currency => s with { Currency = "eur" },
            Wrong.UnknownBooking => s with { BookingId = id + 1000 },
            Wrong.NoBooking => s with { BookingId = null },
            _ => s with { Paid = false },
        };

        var result = await shop.Process().HandleAsync(session, Token);

        Assert.Equal(wrong == Wrong.Unpaid ? ProcessOutcome.NotPaid : ProcessOutcome.Rejected, result.Outcome);
        var booking = await shop.Shop.LoadAsync(id);
        Assert.Equal(BookingStatus.Pending, booking.Status);
        Assert.Null(booking.PaymentReceivedUtc);
        Assert.Empty(booking.StatusChanges);
    }

    [Fact]
    public async Task A_session_naming_another_booking_confirms_only_that_booking_and_only_at_its_own_amount()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var room2 = await shop.Shop.RoomAsync("Garden", rate: 50);
        var (a, sessionA) = await shop.BookingAsync(BookingStatus.Pending);
        var (b, _) = await shop.BookingAsync(BookingStatus.Pending, roomId: room2.Id);   // total 110 too
        Assert.True(shop.Gateway.Pay(sessionA));
        shop.Gateway.Rewrite = s => s with { BookingId = b };

        // The stored total of booking b is 110 as well, so it is honoured, and booking a is left alone.
        Assert.Equal(ProcessOutcome.Confirmed, (await shop.Process().HandleAsync(sessionA, Token)).Outcome);
        Assert.Equal(BookingStatus.Pending, (await shop.Shop.LoadAsync(a)).Status);
        Assert.Equal(BookingStatus.Confirmed, (await shop.Shop.LoadAsync(b)).Status);
    }

    [Fact]
    public async Task A_provider_that_cannot_be_reached_or_knows_no_session_changes_nothing()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);
        Assert.True(shop.Gateway.Pay(session));

        shop.Gateway.Down = true;
        Assert.Equal(ProcessOutcome.Unavailable, (await shop.Process().HandleAsync(session, Token)).Outcome);
        shop.Gateway.Down = false;
        Assert.Equal(ProcessOutcome.NotFound, (await shop.Process().HandleAsync("cs_test_unknown", Token)).Outcome);
        Assert.Equal(BookingStatus.Pending, (await shop.Shop.LoadAsync(id)).Status);
    }

    [Fact]
    public async Task A_settled_legacy_booking_is_left_alone()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var settled = BookingShop.Now.UtcDateTime.AddYears(-1);
        var rows = new List<int>();
        foreach (var (status, paid) in new[] { (BookingStatus.Confirmed, true), (BookingStatus.Pending, false), (BookingStatus.Expired, false) })
        {
            var (id, _) = await shop.BookingAsync(status, hold: null, checkIn: Day.AddDays(rows.Count * 5));
            await shop.SetAsync(id, b => { b.LegacyIsPaid = paid; b.PaymentSettledUtc = settled; b.HoldExpiresUtc = null; });
            rows.Add(id);
        }

        foreach (var id in rows)
        {
            var before = await shop.Shop.LoadAsync(id);
            Assert.True(shop.Gateway.Pay(before.StripeSessionId!));
            var result = await shop.Process().HandleAsync(before.StripeSessionId!, Token);
            Assert.Equal(ProcessOutcome.Rejected, result.Outcome);
            var after = await shop.Shop.LoadAsync(id);
            Assert.Equal((before.Status, before.RefundState, before.PaymentReceivedUtc, before.PaymentSettledUtc, before.PaymentIntentId),
                (after.Status, after.RefundState, after.PaymentReceivedUtc, after.PaymentSettledUtc, after.PaymentIntentId));
            Assert.Empty(after.StatusChanges);
            Assert.Equal(SettleOutcome.NotDue, await shop.Settle().HandleAsync(id, Token));
        }

        Assert.Empty(await shop.Settle().DueAsync(0, 50, Token));
    }

    [Fact]
    public async Task One_paid_session_processed_by_webhook_return_page_and_worker_at_once_confirms_exactly_once()
    {
        await using var shop = await PaymentShop.OpenAsync();
        for (var round = 0; round < 10; round++)
        {
            // A lapsed hold, so that the worker is also due.
            var (id, session) = await shop.BookingAsync(BookingStatus.Pending, PaymentShop.Lapsed, Day.AddDays(round * 4));
            Assert.True(shop.Gateway.Pay(session));

            var results = await Task.WhenAll(
                Task.Run(async () => (await shop.Process().HandleAsync(session, Token)).Outcome.ToString(), Token),
                Task.Run(async () => { await shop.Check().HandleAsync(BookingShop.Ann, id, Token); return "check"; }, Token),
                Task.Run(async () => (await shop.Settle().HandleAsync(id, Token)).ToString(), Token));

            var booking = await shop.Shop.LoadAsync(id);
            Assert.Equal(BookingStatus.Confirmed, booking.Status);
            Assert.Equal(RefundState.None, booking.RefundState);
            var row = Assert.Single(booking.StatusChanges);
            Assert.Equal(BookingStatus.Confirmed, row.Status);
            Assert.True(results.Count(r => r == nameof(ProcessOutcome.Confirmed)) <= 1);
        }
    }

    [Fact]
    public async Task Two_paid_bookings_for_the_same_dates_at_once_confirm_only_one_and_refund_the_other()
    {
        await using var shop = await PaymentShop.OpenAsync();
        for (var round = 0; round < 10; round++)
        {
            var from = Day.AddDays(round * 4);
            var (a, sa) = await shop.BookingAsync(BookingStatus.Expired, checkIn: from);
            var (b, sb) = await shop.BookingAsync(BookingStatus.Expired, checkIn: from, owner: BookingShop.Bob);
            Assert.True(shop.Gateway.Pay(sa));
            Assert.True(shop.Gateway.Pay(sb));

            await Task.WhenAll(Task.Run(() => shop.Process().HandleAsync(sa, Token), Token),
                Task.Run(() => shop.Process().HandleAsync(sb, Token), Token));

            var all = new[] { await shop.Shop.LoadAsync(a), await shop.Shop.LoadAsync(b) };
            Assert.Single(all, x => x.Status == BookingStatus.Confirmed);
            Assert.Single(all, x => x.Status == BookingStatus.Expired && x.RefundState == RefundState.Pending);
        }
    }

    [Fact]
    public async Task Abandoning_while_paying_ends_either_confirmed_or_expired_and_never_both()
    {
        await using var shop = await PaymentShop.OpenAsync();
        for (var round = 0; round < 12; round++)
        {
            var (id, session) = await shop.BookingAsync(BookingStatus.Pending, checkIn: Day.AddDays(round * 4));
            await Task.WhenAll(
                Task.Run(() => shop.Abandon().HandleAsync(BookingShop.Ann, id, Token), Token),
                Task.Run(async () =>
                {
                    if (shop.Gateway.Pay(session))
                        await shop.Process().HandleAsync(session, Token);
                }, Token));

            var booking = await shop.Shop.LoadAsync(id);
            if (booking.PaymentReceivedUtc is not null)
            {
                Assert.Equal(BookingStatus.Confirmed, booking.Status);
                Assert.Equal(RefundState.None, booking.RefundState);
            }
            else
            {
                Assert.Equal(BookingStatus.Expired, booking.Status);
                Assert.NotNull(booking.PaymentSettledUtc);
                Assert.Equal(SessionState.Expired, shop.Gateway.StateOf(session));
            }
        }

    }

    [Fact]
    public async Task Paying_after_the_booking_was_abandoned_is_impossible_but_a_notice_for_it_is_harmless()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);

        await shop.Abandon().HandleAsync(BookingShop.Ann, id, Token);

        Assert.False(shop.Gateway.Pay(session));
        Assert.Equal(ProcessOutcome.NotPaid, (await shop.Process().HandleAsync(session, Token)).Outcome);
        var booking = await shop.Shop.LoadAsync(id);
        Assert.Equal(BookingStatus.Expired, booking.Status);
        Assert.NotNull(booking.PaymentSettledUtc);
        Assert.Null(booking.CheckoutUrl);
    }

    [Fact]
    public async Task Abandoning_after_payment_confirms_instead_of_expiring()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);
        Assert.True(shop.Gateway.Pay(session));

        await shop.Abandon().HandleAsync(BookingShop.Ann, id, Token);

        Assert.Equal(BookingStatus.Confirmed, (await shop.Shop.LoadAsync(id)).Status);
    }

    [Fact]
    public async Task Abandoning_with_the_provider_down_expires_the_booking_unsettled_and_the_worker_settles_it_later()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);
        shop.Gateway.Down = true;

        await shop.Abandon().HandleAsync(BookingShop.Ann, id, Token);

        var booking = await shop.Shop.LoadAsync(id);
        Assert.Equal(BookingStatus.Expired, booking.Status);
        Assert.Null(booking.PaymentSettledUtc);
        Assert.Equal(SettleOutcome.TryLater, await shop.Settle().HandleAsync(id, Token));

        shop.Gateway.Down = false;
        Assert.Equal(SettleOutcome.Settled, await shop.Settle().HandleAsync(id, Token));
        Assert.NotNull((await shop.Shop.LoadAsync(id)).PaymentSettledUtc);
        Assert.Equal(SessionState.Expired, shop.Gateway.StateOf(session));
    }

    [Fact]
    public async Task Abandon_and_check_payment_only_work_on_the_callers_own_booking()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, _) = await shop.BookingAsync(BookingStatus.Pending);

        var abandon = await Assert.ThrowsAsync<AppException>(() => shop.Abandon().HandleAsync(BookingShop.Bob, id, Token));
        var check = await Assert.ThrowsAsync<AppException>(() => shop.Check().HandleAsync(BookingShop.Bob, id, Token));

        Assert.Equal(ErrorCodes.NotFound, abandon.Code);
        Assert.Equal(ErrorCodes.NotFound, check.Code);
        Assert.Equal(BookingStatus.Pending, (await shop.Shop.LoadAsync(id)).Status);
    }

    [Fact]
    public async Task Check_payment_confirms_a_paid_booking_and_reports_an_unreachable_provider()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);

        await shop.Check().HandleAsync(BookingShop.Ann, id, Token);   // unpaid: nothing
        Assert.Equal(BookingStatus.Pending, (await shop.Shop.LoadAsync(id)).Status);

        Assert.True(shop.Gateway.Pay(session));
        shop.Gateway.Down = true;
        var down = await Assert.ThrowsAsync<AppException>(() => shop.Check().HandleAsync(BookingShop.Ann, id, Token));
        Assert.Equal(ErrorCodes.PaymentUnavailable, down.Code);

        shop.Gateway.Down = false;
        await shop.Check().HandleAsync(BookingShop.Ann, id, Token);
        Assert.Equal(BookingStatus.Confirmed, (await shop.Shop.LoadAsync(id)).Status);
        // The page reloaded: still one confirmation.
        await shop.Check().HandleAsync(BookingShop.Ann, id, Token);
        Assert.Single((await shop.Shop.LoadAsync(id)).StatusChanges);
    }

    [Fact]
    public async Task A_booking_without_a_stored_session_has_nothing_to_check()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var id = await shop.Shop.InsertAsync(BookingShop.Ann, Day, Day.AddDays(2), BookingStatus.Pending, PaymentShop.Live);
        shop.Gateway.Down = true;

        await shop.Check().HandleAsync(BookingShop.Ann, id, Token);

        Assert.Equal(BookingStatus.Pending, (await shop.Shop.LoadAsync(id)).Status);
    }
}
