using System.Net.Sockets;
using Business.Payments;
using HotelManagementSystem.Api.Infrastructure.Payments;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Stripe;
using HotelManagementSystem.UnitTests.Business;

namespace HotelManagementSystem.UnitTests.Payments;

/// <summary>The mapping of every Stripe failure to the typed outcomes, against a local stand-in for Stripe's API.</summary>
public sealed class StripePaymentGatewayTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string Key = "sk_test_not_a_real_key";

    private static readonly CheckoutSessionRequest Request = new(42, "HB-000042", "Sea view, Grand", "10 Jul 2026 to 12 Jul 2026, 2 night(s)",
        11000, "usd", new DateTime(2026, 6, 15, 21, 5, 0, DateTimeKind.Utc), "hms-checkout-42");

    private sealed class Capture : ILogger<StripePaymentGateway>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
    }

    private static StripePaymentGateway Gateway(StripeStub stub, Capture? log = null, TimeSpan? timeout = null, int retries = 0)
    {
        var client = new StripeClient(new StripeClientOptions
        {
            ApiKey = Key,
            ApiBase = stub.Url,
            HttpClient = new SystemNetHttpClient(new HttpClient { Timeout = timeout ?? TimeSpan.FromSeconds(10) }, retries),
        });
        return new StripePaymentGateway(client, "https://guest.example.test/", log ?? new Capture());
    }

    [Fact]
    public async Task A_session_is_created_from_the_request_alone()
    {
        await using var stub = await StripeStub.StartAsync();
        stub.Handler = _ => Task.FromResult((200, StripeStub.Session("cs_test_9", reference: "42")));

        var result = await Gateway(stub).CreateSessionAsync(Request, Token);

        Assert.Equal(SessionCreationKind.Created, result.Kind);
        Assert.Equal(("cs_test_9", "https://checkout.stripe.test/pay/cs_test_9"), (result.SessionId, result.Url));
        var sent = Assert.Single(stub.Requests);
        Assert.Equal(("POST", "/v1/checkout/sessions"), (sent.Method, sent.Path));
        Assert.Equal("hms-checkout-42", sent.Headers["Idempotency-Key"]);
        Assert.Equal($"Bearer {Key}", sent.Headers["Authorization"]);
        Assert.Equal("payment", sent.Form["mode"]);
        Assert.Equal("42", sent.Form["client_reference_id"]);
        Assert.Equal("42", sent.Form["metadata[booking_id]"]);
        Assert.Equal("card", sent.Form["allowed_payment_method_types[0]"]);
        Assert.Equal("1", sent.Form["line_items[0][quantity]"]);
        Assert.Equal("11000", sent.Form["line_items[0][price_data][unit_amount]"]);
        Assert.Equal("usd", sent.Form["line_items[0][price_data][currency]"]);
        Assert.Equal("Sea view, Grand", sent.Form["line_items[0][price_data][product_data][name]"]);
        Assert.Equal("https://guest.example.test/booking/42", sent.Form["success_url"]);
        Assert.Equal("https://guest.example.test/booking/42?cancelled=true", sent.Form["cancel_url"]);
        Assert.Equal(new DateTimeOffset(Request.ExpiresAtUtc).ToUnixTimeSeconds().ToString(), sent.Form["expires_at"]);
    }

    [Theory]
    [InlineData(409, SessionCreationKind.KeyInUse)]
    [InlineData(400, SessionCreationKind.Refused)]
    [InlineData(401, SessionCreationKind.Refused)]
    [InlineData(402, SessionCreationKind.Refused)]
    [InlineData(404, SessionCreationKind.Refused)]
    [InlineData(429, SessionCreationKind.Refused)]
    [InlineData(500, SessionCreationKind.Unknown)]
    [InlineData(502, SessionCreationKind.Unknown)]
    [InlineData(503, SessionCreationKind.Unknown)]
    public async Task Every_answer_of_stripe_maps_to_one_outcome(int status, SessionCreationKind expected)
    {
        await using var stub = await StripeStub.StartAsync();
        stub.Handler = _ => Task.FromResult((status, StripeStub.Error("some_code")));

        var result = await Gateway(stub).CreateSessionAsync(Request, Token);

        Assert.Equal(expected, result.Kind);
        Assert.Null(result.SessionId);
    }

    [Fact]
    public async Task Server_errors_are_retried_by_the_client_before_the_outcome_is_unknown()
    {
        await using var stub = await StripeStub.StartAsync();
        stub.Handler = _ => Task.FromResult((500, StripeStub.Error("api_error", "api_error")));

        var result = await Gateway(stub, retries: 2).CreateSessionAsync(Request, Token);

        Assert.Equal(SessionCreationKind.Unknown, result.Kind);
        Assert.Equal(3, stub.Requests.Count);
        // Every attempt carries the same key, so a retry cannot make a second session.
        Assert.Single(stub.Requests.Select(r => r.Headers["Idempotency-Key"]).Distinct());
    }

    [Fact]
    public async Task A_retry_after_a_server_error_that_succeeds_returns_the_session()
    {
        await using var stub = await StripeStub.StartAsync();
        var calls = 0;
        stub.Handler = _ => Task.FromResult(Interlocked.Increment(ref calls) == 1
            ? (500, StripeStub.Error("api_error", "api_error"))
            : (200, StripeStub.Session("cs_test_2")));

        var result = await Gateway(stub, retries: 2).CreateSessionAsync(Request, Token);

        Assert.Equal(SessionCreationKind.Created, result.Kind);
    }

    [Fact]
    public async Task A_timeout_is_unknown_and_a_cancelled_caller_is_not_an_outcome()
    {
        await using var stub = await StripeStub.StartAsync();
        stub.Handler = async _ =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            return (200, StripeStub.Session());
        };

        var result = await Gateway(stub, timeout: TimeSpan.FromMilliseconds(300)).CreateSessionAsync(Request, Token);
        Assert.Equal(SessionCreationKind.Unknown, result.Kind);

        using var cancelled = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Gateway(stub).CreateSessionAsync(Request, cancelled.Token));
    }

    [Fact]
    public async Task A_connection_that_cannot_be_made_is_unknown()
    {
        int port;
        using (var probe = new TcpListener(System.Net.IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        }

        var client = new StripeClient(new StripeClientOptions
        {
            ApiKey = Key, ApiBase = $"http://127.0.0.1:{port}",
            HttpClient = new SystemNetHttpClient(new HttpClient { Timeout = TimeSpan.FromSeconds(3) }, 0),
        });
        var gateway = new StripePaymentGateway(client, "https://guest.example.test", new Capture());

        Assert.Equal(SessionCreationKind.Unknown, (await gateway.CreateSessionAsync(Request, Token)).Kind);
        Assert.Equal(SessionLookupKind.Unavailable, (await gateway.GetSessionAsync("cs_test_1", Token)).Kind);
        Assert.Equal(SessionExpiryKind.Unavailable, (await gateway.ExpireSessionAsync("cs_test_1", Token)).Kind);
    }

    [Fact]
    public async Task A_success_without_an_address_is_unknown_because_a_session_may_exist()
    {
        await using var stub = await StripeStub.StartAsync();
        stub.Handler = _ => Task.FromResult((200, """{"id":"cs_test_1","object":"checkout.session","url":null}"""));

        Assert.Equal(SessionCreationKind.Unknown, (await Gateway(stub).CreateSessionAsync(Request, Token)).Kind);
    }

    [Fact]
    public async Task Without_a_key_nothing_is_sent_and_every_call_says_so()
    {
        var gateway = new StripePaymentGateway(Options.Create(new StripeOptions { ApiKey = " " }),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["WasmUrl"] = "https://g.test" }).Build(),
            new Capture());

        Assert.Equal(SessionCreationKind.Refused, (await gateway.CreateSessionAsync(Request, Token)).Kind);
        Assert.Equal(SessionLookupKind.Unavailable, (await gateway.GetSessionAsync("cs_test_1", Token)).Kind);
        Assert.Equal(SessionExpiryKind.Unavailable, (await gateway.ExpireSessionAsync("cs_test_1", Token)).Kind);
    }

    [Fact]
    public async Task A_paid_session_is_read_with_everything_verification_needs()
    {
        await using var stub = await StripeStub.StartAsync();
        stub.Handler = _ => Task.FromResult((200, StripeStub.Session("cs_test_1", "complete", "paid", "42", 11000, "USD", "pi_1")));

        var lookup = await Gateway(stub).GetSessionAsync("cs_test_1", Token);

        Assert.Equal(SessionLookupKind.Found, lookup.Kind);
        Assert.Equal(new PaymentSession("cs_test_1", SessionState.Complete, true, 42, "usd", 11000, "pi_1"), lookup.Session);
        Assert.Equal(("GET", "/v1/checkout/sessions/cs_test_1"), (stub.Requests.Single().Method, stub.Requests.Single().Path));
    }

    [Theory]
    [InlineData("open", "unpaid", SessionState.Open, false)]
    [InlineData("complete", "unpaid", SessionState.Complete, false)]
    [InlineData("expired", "unpaid", SessionState.Expired, false)]
    [InlineData("complete", "no_payment_required", SessionState.Complete, false)]
    public async Task Only_paid_counts_as_paid(string status, string payment, SessionState state, bool paid)
    {
        await using var stub = await StripeStub.StartAsync();
        stub.Handler = _ => Task.FromResult((200, StripeStub.Session("cs_test_1", status, payment)));

        var session = (await Gateway(stub).GetSessionAsync("cs_test_1", Token)).Session!;

        Assert.Equal((state, paid), (session.State, session.Paid));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("42x")]
    [InlineData("-5")]
    [InlineData("")]
    public async Task A_client_reference_that_is_not_a_booking_number_names_no_booking(string reference)
    {
        await using var stub = await StripeStub.StartAsync();
        stub.Handler = _ => Task.FromResult((200, StripeStub.Session(reference: reference)));

        Assert.Null((await Gateway(stub).GetSessionAsync("cs_test_1", Token)).Session!.BookingId);
    }

    [Theory]
    [InlineData(404, SessionLookupKind.NotFound)]
    [InlineData(401, SessionLookupKind.Unavailable)]
    [InlineData(429, SessionLookupKind.Unavailable)]
    [InlineData(500, SessionLookupKind.Unavailable)]
    public async Task Reading_a_session_maps_failures(int status, SessionLookupKind expected)
    {
        await using var stub = await StripeStub.StartAsync();
        stub.Handler = _ => Task.FromResult((status, StripeStub.Error("x")));

        Assert.Equal(expected, (await Gateway(stub).GetSessionAsync("cs_test_1", Token)).Kind);
    }

    [Theory]
    [InlineData("../v1/customers")]
    [InlineData("cs_test_1/expire")]
    [InlineData("pi_123")]
    [InlineData("cs_test_1?x=y")]
    public async Task An_id_that_is_not_a_session_id_never_reaches_stripe(string id)
    {
        await using var stub = await StripeStub.StartAsync();
        var gateway = Gateway(stub);

        Assert.Equal(SessionLookupKind.NotFound, (await gateway.GetSessionAsync(id, Token)).Kind);
        Assert.Equal(SessionExpiryKind.NotFound, (await gateway.ExpireSessionAsync(id, Token)).Kind);
        Assert.Empty(stub.Requests);
    }

    [Theory]
    [InlineData(200, "expired", SessionExpiryKind.Expired)]
    [InlineData(200, "open", SessionExpiryKind.NotOpen)]
    [InlineData(400, null, SessionExpiryKind.NotOpen)]
    [InlineData(404, null, SessionExpiryKind.NotFound)]
    [InlineData(500, null, SessionExpiryKind.Unavailable)]
    [InlineData(429, null, SessionExpiryKind.Unavailable)]
    [InlineData(401, null, SessionExpiryKind.Unavailable)]
    public async Task Expiring_a_session_maps_every_answer(int status, string? sessionStatus, SessionExpiryKind expected)
    {
        await using var stub = await StripeStub.StartAsync();
        stub.Handler = _ => Task.FromResult((status, sessionStatus is null ? StripeStub.Error("x") : StripeStub.Session(status: sessionStatus)));

        Assert.Equal(expected, (await Gateway(stub).ExpireSessionAsync("cs_test_1", Token)).Kind);
        Assert.Equal(("POST", "/v1/checkout/sessions/cs_test_1/expire"), (stub.Requests.First().Method, stub.Requests.First().Path));
    }

    [Fact]
    public async Task Neither_the_key_nor_the_guest_details_reach_the_log()
    {
        await using var stub = await StripeStub.StartAsync();
        stub.Handler = _ => Task.FromResult((500, StripeStub.Error("api_error", "api_error")));
        var log = new Capture();

        await Gateway(stub, log).CreateSessionAsync(Request, Token);
        await Gateway(stub, log).GetSessionAsync("cs_test_1", Token);
        await Gateway(stub, log).ExpireSessionAsync("cs_test_1", Token);

        Assert.NotEmpty(log.Lines);
        Assert.All(log.Lines, line =>
        {
            Assert.DoesNotContain(Key, line);
            Assert.DoesNotContain("Sea view", line);
            Assert.DoesNotContain("guest.example", line);
        });
    }
}
