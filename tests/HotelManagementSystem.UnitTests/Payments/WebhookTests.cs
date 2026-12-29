using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Business.Payments;
using Common.Contracts.Shared;
using DataAccess.Data;
using HotelManagementSystem.Api.Controllers;
using HotelManagementSystem.Api.Infrastructure.Payments;
using HotelManagementSystem.UnitTests.Business;
using HotelManagementSystem.UnitTests.Platform;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using BookingStatus = DataAccess.Data.BookingStatus;

namespace HotelManagementSystem.UnitTests.Payments;

/// <summary>
/// E16 (architecture 5.4): the signature is checked with the real Stripe.net verifier, only the session id is taken from
/// the body, repeats and unknown events are harmless. Signatures are made the way Stripe makes them, with a local secret.
/// </summary>
public sealed class WebhookTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string Secret = "whsec_local_test_secret";
    private const string Route = "/api/payments/stripe-webhook";

    private static string Event(string type, string sessionId = "cs_test_1") =>
        $$$"""
        {"id":"evt_1","object":"event","api_version":"2020-08-27","created":{{{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}}},"livemode":false,
         "pending_webhooks":1,"type":"{{{type}}}","data":{"object":{"id":"{{{sessionId}}}","object":"checkout.session",
         "client_reference_id":"9999","amount_total":1,"currency":"eur","payment_status":"paid"} } }
        """;

    private static string Sign(string body, string secret = Secret, long? at = null)
    {
        var t = at ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{t}.{body}"));
        return $"t={t},v1={Convert.ToHexStringLower(hash)}";
    }

    private static HttpRequestMessage Post(string body, string? signature)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Route) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (signature is not null)
            request.Headers.TryAddWithoutValidation("Stripe-Signature", signature);
        return request;
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    [Fact]
    public async Task The_route_is_public_and_a_missing_secret_answers_503()
    {
        await using var host = ApiHost.Create();
        using var client = host.CreateClient();

        var response = await client.SendAsync(Post(Event("checkout.session.completed"), null), Token);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(ErrorCodes.PaymentUnavailable, await CodeAsync(response));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("garbage")]
    [InlineData("wrong-secret")]
    [InlineData("tampered-body")]
    [InlineData("old-timestamp")]
    public async Task A_missing_or_wrong_signature_answers_400_and_changes_nothing(string kind)
    {
        await using var host = ApiHost.Create("Production", ("Stripe:WebhookSecret", Secret));
        using var client = host.CreateClient();
        var body = Event("checkout.session.completed");
        string? signature = kind switch
        {
            "missing" => null,
            "garbage" => "nonsense",
            "wrong-secret" => Sign(body, "whsec_other"),
            "tampered-body" => Sign(body.Replace("cs_test_1", "cs_test_2")),
            _ => Sign(body, at: DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds()),
        };

        var response = await client.SendAsync(Post(body, signature), Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.InvalidSignature, await CodeAsync(response));
    }

    [Fact]
    public async Task A_signed_body_that_is_not_an_event_answers_400()
    {
        await using var host = ApiHost.Create("Production", ("Stripe:WebhookSecret", Secret));
        using var client = host.CreateClient();

        foreach (var body in new[] { "", "not json", "[1,2]" })
        {
            var response = await client.SendAsync(Post(body, Sign(body)), Token);
            Assert.True(response.StatusCode is HttpStatusCode.BadRequest, $"body '{body}' gave {response.StatusCode}");
        }
    }

    [Fact]
    public async Task A_signed_event_of_another_type_is_acknowledged_and_does_nothing()
    {
        await using var host = ApiHost.Create("Production", ("Stripe:WebhookSecret", Secret));
        using var client = host.CreateClient();

        foreach (var type in new[] { "charge.refunded", "refund.updated", "refund.failed", "customer.created", "checkout.session.expired" })
        {
            var body = Event(type);
            var response = await client.SendAsync(Post(body, Sign(body)), Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task A_body_over_the_limit_is_refused_before_it_is_parsed()
    {
        await using var host = ApiHost.Create("Production", ("Stripe:WebhookSecret", Secret));
        using var client = host.CreateClient();
        var body = new string(' ', PaymentsController.MaxBodyBytes + 1);

        var response = await client.SendAsync(Post(body, Sign(body)), Token);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task A_body_without_a_length_header_over_the_limit_is_refused_too()
    {
        var stream = new MemoryStream(new byte[PaymentsController.MaxBodyBytes + 1]);
        Assert.Null(await PaymentsController.ReadBodyAsync(stream, Token));
        Assert.Equal("{}", await PaymentsController.ReadBodyAsync(new MemoryStream("{}"u8.ToArray()), Token));
    }

    private static PaymentsController Controller(string body, string? signature) => new(NullLogger<PaymentsController>.Instance)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                Request =
                {
                    Body = new MemoryStream(Encoding.UTF8.GetBytes(body)),
                    Headers = { ["Stripe-Signature"] = signature ?? "" },
                },
            },
        },
    };

    private static IOptions<StripeOptions> Options => Microsoft.Extensions.Options.Options.Create(new StripeOptions { WebhookSecret = Secret });

    [Fact]
    public async Task A_signed_completed_notice_confirms_the_booking_once_even_when_sent_again_or_at_once()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);
        Assert.True(shop.Gateway.Pay(session));
        // The body's own booking, amount and currency are lies; only the id counts.
        var body = Event("checkout.session.completed", session);

        async Task<int> SendAsync()
        {
            var result = await Controller(body, Sign(body)).StripeWebhook(Options, shop.Process(), shop.Notice(), Token);
            return ((IStatusCodeActionResult)result).StatusCode ?? 0;
        }

        var codes = await Task.WhenAll(Task.Run(SendAsync, Token), Task.Run(SendAsync, Token), Task.Run(SendAsync, Token));
        Assert.All(codes, c => Assert.Equal(200, c));
        Assert.Equal(200, await SendAsync());

        var booking = await shop.Shop.LoadAsync(id);
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.Single(booking.StatusChanges);
    }

    [Fact]
    public async Task The_async_payment_succeeded_notice_is_handled_like_completed()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);
        Assert.True(shop.Gateway.Pay(session));
        var body = Event("checkout.session.async_payment_succeeded", session);

        await Controller(body, Sign(body)).StripeWebhook(Options, shop.Process(), shop.Notice(), Token);

        Assert.Equal(BookingStatus.Confirmed, (await shop.Shop.LoadAsync(id)).Status);
    }

    [Fact]
    public async Task A_notice_for_an_unpaid_or_unknown_session_is_acknowledged_and_changes_nothing()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);

        foreach (var sessionId in new[] { session, "cs_test_unknown" })
        {
            var body = Event("checkout.session.completed", sessionId);
            var result = await Controller(body, Sign(body)).StripeWebhook(Options, shop.Process(), shop.Notice(), Token);
            Assert.Equal(200, ((IStatusCodeActionResult)result).StatusCode);
        }

        Assert.Equal(BookingStatus.Pending, (await shop.Shop.LoadAsync(id)).Status);
    }

    [Fact]
    public async Task When_stripe_cannot_be_read_the_notice_gets_503_so_that_stripe_sends_it_again()
    {
        await using var shop = await PaymentShop.OpenAsync();
        var (id, session) = await shop.BookingAsync(BookingStatus.Pending);
        Assert.True(shop.Gateway.Pay(session));
        shop.Gateway.Down = true;
        var body = Event("checkout.session.completed", session);

        var result = await Controller(body, Sign(body)).StripeWebhook(Options, shop.Process(), shop.Notice(), Token);

        Assert.Equal(503, ((IStatusCodeActionResult)result).StatusCode);
        Assert.Equal(BookingStatus.Pending, (await shop.Shop.LoadAsync(id)).Status);
    }
}
