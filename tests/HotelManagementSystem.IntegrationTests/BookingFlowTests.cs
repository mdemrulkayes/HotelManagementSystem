using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Business.Payments;
using HotelManagementSystem.IntegrationTests.Infrastructure;
using HotelManagementSystem.UnitTests.Business;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HotelManagementSystem.IntegrationTests;

/// <summary>
/// AC-M3-07, AC-M4-02, AC-M4-03, AC-M4-06, AC-RF-03: whole money journeys through the real host, its routes, signature
/// check, workers and database. Only the payment provider and the mail server are doubles. Each test takes its own rooms.
/// </summary>
public sealed class BookingFlowTests(BookingFlowHost host) : IClassFixture<BookingFlowHost>
{
    private const string Secret = "whsec_integration_test_secret";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly DateOnly Start = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30);

    [Fact]
    public async Task M3_07_guests_checking_out_overlapping_dates_of_one_room_at_once_get_exactly_one_hold()
    {
        var (api, gateway) = (host.Api, host.Gateway);
        var guests = Enumerable.Range(1, 4).Select(i => Guest(api, $"race-{i}")).ToArray();
        // Sign everybody in first, so that the race is about the room and not about creating accounts.
        foreach (var guest in guests)
            Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync("/api/me", Token)).StatusCode);

        for (var round = 1; round <= 20; round++)
        {
            var room = await RoomAsync($"Qa Crowd {round:000}");

            // Four different ranges, each of which shares the night of day 2 with all the others.
            var answers = await Task.WhenAll(guests.Select((guest, i) => Task.Run(() => CheckoutAsync(guest, room,
                Start.AddDays(i % 3), Start.AddDays(3 + i / 2)), Token)));

            Assert.Single(answers, a => a.StatusCode == HttpStatusCode.Created);
            foreach (var lost in answers.Where(a => a.StatusCode != HttpStatusCode.Created))
                await lost.ProblemAsync(HttpStatusCode.Conflict, "room_unavailable");
            Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM Bookings WHERE RoomId = @r", ("@r", room)));
            var booking = await CountAsync("SELECT Id FROM Bookings WHERE RoomId = @r", ("@r", room));
            Assert.Single(gateway.Inner.Sessions, s => s.Request.BookingId == booking);
        }
    }

    [Fact]
    public async Task M4_02_a_forged_notice_confirms_nothing_and_the_real_one_confirms_and_mails_once()
    {
        var (api, gateway) = (host.Api, host.Gateway);
        using var guest = Guest(api, "forged");
        var room = await RoomAsync("Qa Crowd 031");
        var id = await BookAsync(guest, room);
        var session = gateway.Pay(id);

        foreach (var signature in new[] { null, "t=1,v1=00", Sign(Notice(session), "whsec_somebody_else") })
        {
            var forged = await NotifyAsync(api, session, signature);
            await forged.ProblemAsync(HttpStatusCode.BadRequest, "invalid_signature");
        }

        Assert.Equal("Pending", await StatusAsync(guest, id));
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM EmailMessages WHERE BookingId = @b", ("@b", id)));

        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.OK, (await NotifyAsync(api, session, Sign(Notice(session), Secret))).StatusCode);

        Assert.Equal("Confirmed", await StatusAsync(guest, id));
        // The email worker of the host sends the one confirmation.
        await EventuallyAsync(() => CountAsync(
            "SELECT COUNT(*) FROM EmailMessages WHERE BookingId = @b AND SentUtc IS NOT NULL", ("@b", id)), 1);
        Assert.Single(api.Mail.Sent, m => m.To == "forged@example.test");
    }

    [Fact]
    public async Task M4_06_money_for_a_lapsed_booking_whose_dates_were_taken_is_refunded_not_confirmed()
    {
        var (api, gateway) = (host.Api, host.Gateway);
        using var late = Guest(api, "late");
        using var quick = Guest(api, "quick");
        var room = await RoomAsync("Qa Crowd 032");
        var first = await BookAsync(late, room);
        await Database.ExecuteAsync(host.ConnectionString,
            "UPDATE Bookings SET HoldExpiresUtc = DATEADD(minute, -1, SYSUTCDATETIME()) WHERE Id = @b", ("@b", first));
        var second = await BookAsync(quick, room);
        var quickSession = gateway.Pay(second);
        await NotifyAsync(api, quickSession, Sign(Notice(quickSession), Secret));

        var lateSession = gateway.Pay(first);
        var answer = await NotifyAsync(api, lateSession, Sign(Notice(lateSession), Secret));

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("Confirmed", await StatusAsync(quick, second));
        Assert.Equal("Expired", await StatusAsync(late, first));
        // The refund worker of the host returns the money, once.
        await EventuallyAsync(() => RefundStateAsync(first), "Refunded");
        Assert.Single(gateway.Inner.Refunds, r => r.IntentId == $"pi_{lateSession}");
    }

    [Fact]
    public async Task RF_03_cancels_at_once_while_the_worker_runs_return_the_money_once()
    {
        var (api, gateway) = (host.Api, host.Gateway);
        using var guest = Guest(api, "canceller");
        var room = await RoomAsync("Qa Crowd 033");
        var id = await BookAsync(guest, room);
        var session = gateway.Pay(id);
        await NotifyAsync(api, session, Sign(Notice(session), Secret));

        var answers = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => Task.Run(() => guest.PostAsync($"/api/bookings/{id}/cancel", null, Token), Token)));

        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
        Assert.All(answers.Where(a => a.StatusCode != HttpStatusCode.OK),
            a => Assert.Equal(HttpStatusCode.Conflict, a.StatusCode));
        await EventuallyAsync(() => RefundStateAsync(id), "Refunded");
        // A repeat after the refund changes nothing either.
        var again = await guest.PostAsync($"/api/bookings/{id}/cancel", null, Token);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Single(gateway.Inner.Refunds, r => r.IntentId == $"pi_{session}");
        await EventuallyAsync(() => CountAsync(
            "SELECT COUNT(*) FROM EmailMessages WHERE BookingId = @b AND SentUtc IS NOT NULL", ("@b", id)), 2);
        Assert.Equal(2, api.Mail.Sent.Count(m => m.To == "canceller@example.test"));
    }

    private static HttpClient Guest(ApiFactory api, string name) =>
        api.ClientFor(LocalProvider.Primary.Token("flow-" + name, name + "@example.test", name: "Flow " + name));

    private static Task<HttpResponseMessage> CheckoutAsync(HttpClient guest, int room, DateOnly checkIn, DateOnly checkOut) =>
        guest.PostAsJsonAsync("/api/bookings",
            new { roomId = room, checkIn = checkIn.ToString("yyyy-MM-dd"), checkOut = checkOut.ToString("yyyy-MM-dd"), guests = 1 },
            Token);

    private static async Task<int> BookAsync(HttpClient guest, int room)
    {
        var response = await CheckoutAsync(guest, room, Start, Start.AddDays(2));
        return (await response.JsonAsync(HttpStatusCode.Created)).GetProperty("bookingId").GetInt32();
    }

    private static async Task<string> StatusAsync(HttpClient guest, int id)
    {
        var result = await (await guest.GetAsync($"/api/bookings/{id}", Token)).JsonAsync();
        return result.GetProperty("status").GetString()!.ToLowerInvariant() switch
        {
            "pending" => "Pending",
            "confirmed" => "Confirmed",
            "expired" => "Expired",
            var other => other,
        };
    }

    private static string Notice(string session) =>
        $$$"""
        {"id":"evt_1","object":"event","api_version":"2020-08-27","created":{{{DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 600 * 600}}},"livemode":false,
         "pending_webhooks":1,"type":"checkout.session.completed","data":{"object":{"id":"{{{session}}}","object":"checkout.session"} } }
        """;

    private static string Sign(string body, string secret)
    {
        var time = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{time}.{body}"));
        return $"t={time},v1={Convert.ToHexStringLower(hash)}";
    }

    private static async Task<HttpResponseMessage> NotifyAsync(ApiFactory api, string session, string? signature)
    {
        var client = api.CreateHttpsClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/stripe-webhook")
        {
            Content = new StringContent(Notice(session), Encoding.UTF8, "application/json"),
        };
        if (signature is not null)
            request.Headers.TryAddWithoutValidation("Stripe-Signature", signature);
        return await client.SendAsync(request, Token);
    }

    private Task<int> RoomAsync(string name) => Database.ScalarAsync<int>(host.ConnectionString,
        "SELECT Id FROM HotelRooms WHERE Name = @n", ("@n", name));

    private Task<int> CountAsync(string sql, params (string, object)[] parameters) =>
        Database.ScalarAsync<int>(host.ConnectionString, sql, parameters);

    private async Task<string> RefundStateAsync(int id) =>
        await CountAsync("SELECT CAST(RefundState AS int) FROM Bookings WHERE Id = @b", ("@b", id)) switch
        {
            (int)DataAccess.Data.RefundState.Refunded => "Refunded",
            var other => ((DataAccess.Data.RefundState)other).ToString(),
        };

    /// <summary>Waits for a worker of the host, which runs every 10 seconds.</summary>
    private static async Task EventuallyAsync<T>(Func<Task<T>> read, T expected)
    {
        var deadline = DateTime.UtcNow.AddSeconds(45);
        T actual;
        while (!EqualityComparer<T>.Default.Equals(actual = await read(), expected) && DateTime.UtcNow < deadline)
            await Task.Delay(500, Token);
        Assert.Equal(expected, actual);
    }
}

/// <summary>
/// One host per database: a second API on the same database would have its own workers, which would take this one's
/// emails and refunds.
/// </summary>
public sealed class BookingFlowHost(SqlServerFixture server) : IAsyncLifetime
{
    private readonly CatalogueApi _catalogue = new(server);

    public string ConnectionString => _catalogue.ConnectionString;

    internal ProviderDouble Gateway { get; } = new();

    internal ApiFactory Api { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await _catalogue.InitializeAsync();
        Api = new ApiFactory(ConnectionString,
            settings: new Dictionary<string, string> { ["Stripe:WebhookSecret"] = "whsec_integration_test_secret" },
            services: collection =>
            {
                collection.RemoveAll<IPaymentGateway>();
                collection.AddSingleton<IPaymentGateway>(Gateway);
            });
    }

    public async ValueTask DisposeAsync()
    {
        if (Api is not null)
            await Api.DisposeAsync();
        await _catalogue.DisposeAsync();
    }
}

/// <summary>AC-RF-04: money taken by the old application, on an upgraded database, goes back through the same API.</summary>
public sealed class MigratedRefundTests(UpgradedApi upgraded) : IClassFixture<UpgradedApi>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_04_an_order_paid_in_the_old_application_is_cancelled_and_refunded_through_its_session()
    {
        var gateway = new ProviderDouble();
        await using var api = new ApiFactory(upgraded.ConnectionString, services: collection =>
        {
            collection.RemoveAll<IPaymentGateway>();
            collection.AddSingleton<IPaymentGateway>(gateway);
        });
        // A paid order of its own, shaped as the migration leaves one: the old session id, no intent, no rate.
        var total = 250.00m;
        var session = gateway.Inner.Create(new CheckoutSessionRequest(0, "old", "old", "old", 25_000, "usd",
            DateTime.UtcNow.AddHours(1), "old-order")).SessionId!;
        var paid = gateway.Inner.Sessions.Single(s => s.Id == session);
        paid.State = SessionState.Complete;
        paid.Paid = true;
        gateway.Inner.AddPayment($"pi_{session}", 25_000);
        using var guest = api.ClientFor(LocalProvider.Primary.Token("subject-of-gina", UpgradedApi.Guest, name: "Gina Guest"));
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync("/api/me", Token)).StatusCode);
        var id = await Database.ScalarAsync<int>(upgraded.ConnectionString, """
            INSERT INTO Bookings (UserId, RoomId, GuestName, GuestEmail, CheckIn, CheckOut, Subtotal, TaxPercent, Tax,
                Total, CancellationWindowDays, Status, RefundState, StripeSessionId, LegacyIsPaid, PaymentSettledUtc,
                RefundAttempt, RefundTries, NeedsReview)
            OUTPUT INSERTED.Id
            SELECT UserId, 5, N'Gina Guest', NULL, DATEADD(day, 40, CAST(SYSUTCDATETIME() AS date)),
                DATEADD(day, 42, CAST(SYSUTCDATETIME() AS date)), @total, 0, 0, @total, 2, @status, 0, @session, 1,
                SYSUTCDATETIME(), 0, 0, 0
            FROM Bookings WHERE Id = 1
            """, ("@total", total), ("@status", (int)DataAccess.Data.BookingStatus.Confirmed), ("@session", session));

        var cancelled = await (await guest.PostAsync($"/api/bookings/{id}/cancel", null, Token)).JsonAsync();

        Assert.Equal(id, cancelled.GetProperty("bookingId").GetInt32());
        var deadline = DateTime.UtcNow.AddSeconds(45);
        while (gateway.Inner.Refunds.Count == 0 && DateTime.UtcNow < deadline)
            await Task.Delay(500, Token);
        var refund = Assert.Single(gateway.Inner.Refunds);
        Assert.Equal((25_000L, $"pi_{session}"), (refund.Amount, refund.IntentId));
        var state = (int)DataAccess.Data.RefundState.Refunded;
        while (await CountAsync("SELECT CAST(RefundState AS int) FROM Bookings WHERE Id = @b", ("@b", id)) != state
            && DateTime.UtcNow < deadline)
            await Task.Delay(500, Token);
        Assert.Equal(state, await CountAsync("SELECT CAST(RefundState AS int) FROM Bookings WHERE Id = @b", ("@b", id)));
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM Bookings WHERE Id = @b AND PaymentIntentId = @i",
            ("@b", id), ("@i", $"pi_{session}")));
    }

    private Task<int> CountAsync(string sql, params (string, object)[] parameters) =>
        Database.ScalarAsync<int>(upgraded.ConnectionString, sql, parameters);
}
