#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Business.Payments;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;

namespace HotelManagementSystem.Api.Infrastructure.Payments;

/// <summary>
/// The only <see cref="IPaymentGateway"/> in the application (architecture 6.8): always real Stripe. Every way a call
/// can end is an outcome. Timeout 10 s per attempt and 2 network retries, as architecture 8 says. Never logs keys,
/// request bodies or guest details.
/// </summary>
public sealed partial class StripePaymentGateway : IPaymentGateway
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private const int MaxNetworkRetries = 2;

    [GeneratedRegex("^cs_[A-Za-z0-9_]{1,250}$")]
    private static partial Regex SessionIdPattern();

    [GeneratedRegex("^re_[A-Za-z0-9_]{1,250}$")]
    private static partial Regex RefundIdPattern();

    [GeneratedRegex("^pi_[A-Za-z0-9_]{1,250}$")]
    private static partial Regex IntentIdPattern();

    private readonly ILogger<StripePaymentGateway> _logger;
    private readonly string _guestBaseUrl;
    private readonly Lazy<StripeClient?> _client;

    public StripePaymentGateway(IOptions<StripeOptions> options, IConfiguration configuration,
        ILogger<StripePaymentGateway> logger)
    {
        _logger = logger;
        _guestBaseUrl = (configuration["WasmUrl"] ?? "").TrimEnd('/');
        var key = options.Value.ApiKey;
        _client = new Lazy<StripeClient?>(() => string.IsNullOrWhiteSpace(key) ? null : CreateClient(key.Trim(), null));
    }

    /// <summary>For tests: a client pointed at a local stand-in for Stripe.</summary>
    internal StripePaymentGateway(StripeClient client, string guestBaseUrl, ILogger<StripePaymentGateway> logger)
    {
        _logger = logger;
        _guestBaseUrl = guestBaseUrl.TrimEnd('/');
        _client = new Lazy<StripeClient?>(client);
    }

    /// <summary>A client with its own HTTP client, so the global Stripe settings of the old checkout do not matter.</summary>
    internal static StripeClient CreateClient(string apiKey, string? apiBase) => new(new StripeClientOptions
    {
        ApiKey = apiKey,
        ApiBase = apiBase,
        HttpClient = new SystemNetHttpClient(
            new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) }) { Timeout = Timeout },
            MaxNetworkRetries),
    });

    public async Task<SessionCreation> CreateSessionAsync(CheckoutSessionRequest request, CancellationToken ct)
    {
        if (_client.Value is not { } client)
            return SessionCreation.Refused("Stripe is not configured.");
        if (string.IsNullOrEmpty(_guestBaseUrl))
            return SessionCreation.Refused("The guest site address is not configured.");

        var booking = request.BookingId.ToString(CultureInfo.InvariantCulture);
        var options = new SessionCreateOptions
        {
            Mode = "payment",
            AllowedPaymentMethodTypes = ["card"],
            ClientReferenceId = booking,
            Metadata = new Dictionary<string, string> { ["booking_id"] = booking },
            SuccessUrl = $"{_guestBaseUrl}/booking/{booking}",
            CancelUrl = $"{_guestBaseUrl}/booking/{booking}?cancelled=true",
            ExpiresAt = DateTime.SpecifyKind(request.ExpiresAtUtc, DateTimeKind.Utc),
            LineItems =
            [
                new SessionLineItemOptions
                {
                    Quantity = 1,
                    PriceData = new SessionLineItemPriceDataOptions
                    {
                        Currency = request.Currency,
                        UnitAmount = request.AmountCents,
                        ProductData = new SessionLineItemPriceDataProductDataOptions
                        {
                            Name = request.ProductName,
                            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description,
                        },
                    },
                },
            ],
        };

        try
        {
            var session = await new SessionService(client).CreateAsync(options,
                new RequestOptions { IdempotencyKey = request.IdempotencyKey }, ct);
            if (string.IsNullOrEmpty(session?.Id) || string.IsNullOrEmpty(session.Url))
                // A session may exist but cannot be handed out.
                return SessionCreation.Unknown("Stripe answered without a session address.");
            return SessionCreation.Created(session.Id, session.Url);
        }
        catch (Exception e) when (!IsCallerCancel(e, ct))
        {
            var outcome = CreationOutcome(e);
            _logger.LogWarning("Creating the payment session of booking {BookingId} ended as {Outcome} ({Status}, {Error})",
                request.BookingId, outcome.Kind, StatusOf(e), ErrorCodeOf(e));
            return outcome;
        }
    }

    public async Task<SessionLookup> GetSessionAsync(string sessionId, CancellationToken ct)
    {
        if (_client.Value is not { } client)
            return SessionLookup.Unavailable();
        // The id becomes part of a path: nothing but a session id goes out.
        if (!SessionIdPattern().IsMatch(sessionId))
            return SessionLookup.NotFound();

        try
        {
            var session = await new SessionService(client).GetAsync(sessionId, cancellationToken: ct);
            return SessionLookup.Found(new PaymentSession(
                session.Id,
                session.Status switch { "complete" => SessionState.Complete, "expired" => SessionState.Expired, _ => SessionState.Open },
                session.PaymentStatus == "paid",
                BookingIdOf(session.ClientReferenceId),
                session.Currency?.ToLowerInvariant(),
                session.AmountTotal,
                session.PaymentIntentId));
        }
        catch (StripeException e) when (e.HttpStatusCode == HttpStatusCode.NotFound)
        {
            return SessionLookup.NotFound();
        }
        catch (Exception e) when (!IsCallerCancel(e, ct))
        {
            _logger.LogWarning("Reading a payment session failed ({Status}, {Error})", StatusOf(e), ErrorCodeOf(e));
            return SessionLookup.Unavailable();
        }
    }

    public async Task<SessionExpiry> ExpireSessionAsync(string sessionId, CancellationToken ct)
    {
        if (_client.Value is not { } client)
            return SessionExpiry.Unavailable();
        if (!SessionIdPattern().IsMatch(sessionId))
            return SessionExpiry.NotFound();

        try
        {
            var session = await new SessionService(client).ExpireAsync(sessionId, cancellationToken: ct);
            return session.Status == "expired" ? SessionExpiry.Expired() : SessionExpiry.NotOpen();
        }
        catch (StripeException e) when (e.HttpStatusCode == HttpStatusCode.NotFound)
        {
            return SessionExpiry.NotFound();
        }
        catch (StripeException e) when (e.HttpStatusCode == HttpStatusCode.BadRequest)
        {
            // "Only open sessions can be expired": the caller reads the session to learn what it is.
            return SessionExpiry.NotOpen();
        }
        catch (Exception e) when (!IsCallerCancel(e, ct))
        {
            _logger.LogWarning("Expiring a payment session failed ({Status}, {Error})", StatusOf(e), ErrorCodeOf(e));
            return SessionExpiry.Unavailable();
        }
    }

    public async Task<RefundLookup> GetRefundAsync(string refundId, CancellationToken ct)
    {
        if (_client.Value is not { } client)
            return RefundLookup.Unavailable();
        if (!RefundIdPattern().IsMatch(refundId))
            return RefundLookup.NotFound();

        try
        {
            return RefundLookup.Found(RefundOf(await new RefundService(client).GetAsync(refundId, cancellationToken: ct)));
        }
        catch (StripeException e) when (e.HttpStatusCode == HttpStatusCode.NotFound)
        {
            return RefundLookup.NotFound();
        }
        catch (Exception e) when (!IsCallerCancel(e, ct))
        {
            _logger.LogWarning("Reading a refund failed ({Status}, {Error})", StatusOf(e), ErrorCodeOf(e));
            return RefundLookup.Unavailable();
        }
    }

    public async Task<PaymentIntentLookup> GetPaymentAsync(string paymentIntentId, CancellationToken ct)
    {
        if (_client.Value is not { } client)
            return PaymentIntentLookup.Unavailable();
        if (!IntentIdPattern().IsMatch(paymentIntentId))
            return PaymentIntentLookup.NotFound();

        try
        {
            var intent = await new PaymentIntentService(client).GetAsync(paymentIntentId, cancellationToken: ct);
            return PaymentIntentLookup.Found(new PaymentIntentInfo(intent.Id, intent.AmountReceived, intent.Currency?.ToLowerInvariant()));
        }
        catch (StripeException e) when (e.HttpStatusCode == HttpStatusCode.NotFound)
        {
            return PaymentIntentLookup.NotFound();
        }
        catch (Exception e) when (!IsCallerCancel(e, ct))
        {
            _logger.LogWarning("Reading a payment failed ({Status}, {Error})", StatusOf(e), ErrorCodeOf(e));
            return PaymentIntentLookup.Unavailable();
        }
    }

    public async Task<RefundList> ListRefundsAsync(string paymentIntentId, CancellationToken ct)
    {
        if (_client.Value is not { } client)
            return RefundList.Unavailable();
        if (!IntentIdPattern().IsMatch(paymentIntentId))
            return RefundList.NotFound();

        try
        {
            var page = await new RefundService(client).ListAsync(
                new RefundListOptions { PaymentIntent = paymentIntentId, Limit = 100 }, cancellationToken: ct);
            if (page.HasMore)
            {
                // A partial list could hide a refund and let money go out twice: treat it as unknown.
                _logger.LogWarning("A payment has more refunds than one page; the refund waits for an Admin");
                return RefundList.Unavailable();
            }

            return RefundList.Found([.. page.Data.Select(RefundOf)]);
        }
        catch (StripeException e) when (e.HttpStatusCode == HttpStatusCode.NotFound)
        {
            return RefundList.NotFound();
        }
        catch (Exception e) when (!IsCallerCancel(e, ct))
        {
            _logger.LogWarning("Listing refunds failed ({Status}, {Error})", StatusOf(e), ErrorCodeOf(e));
            return RefundList.Unavailable();
        }
    }

    public async Task<RefundCreation> CreateRefundAsync(RefundRequest request, CancellationToken ct)
    {
        if (_client.Value is not { } client)
            return RefundCreation.Unknown("Stripe is not configured.");
        if (!IntentIdPattern().IsMatch(request.PaymentIntentId))
            return RefundCreation.Refused("the payment reference is not valid");

        try
        {
            var refund = await new RefundService(client).CreateAsync(
                new RefundCreateOptions
                {
                    PaymentIntent = request.PaymentIntentId,
                    Amount = request.AmountCents,
                    Metadata = new Dictionary<string, string>
                    {
                        ["booking_id"] = request.BookingId.ToString(CultureInfo.InvariantCulture),
                    },
                },
                new RequestOptions { IdempotencyKey = request.IdempotencyKey }, ct);
            return string.IsNullOrEmpty(refund?.Id)
                ? RefundCreation.Unknown("Stripe answered without a refund.")
                : RefundCreation.Created(RefundOf(refund));
        }
        catch (Exception e) when (!IsCallerCancel(e, ct))
        {
            var outcome = RefundCreationOutcome(e);
            _logger.LogWarning("Creating the refund of booking {BookingId} ended as {Outcome} ({Status}, {Error})",
                request.BookingId, outcome.Kind, StatusOf(e), ErrorCodeOf(e));
            return outcome;
        }
    }

    /// <summary>
    /// "Already refunded" goes back to reading the refunds. A 409 (same key still running), 429, 5xx, timeouts and
    /// connection errors may have made a refund, so they are unknown. Other 4xx are refusals.
    /// </summary>
    private static RefundCreation RefundCreationOutcome(Exception e)
    {
        if (e is not StripeException stripe)
            return RefundCreation.Unknown(e.GetType().Name);
        var status = (int)stripe.HttpStatusCode;
        var code = stripe.StripeError?.Code;
        if (code == "charge_already_refunded")
            return RefundCreation.AlreadyRefunded();
        if (status is (int)HttpStatusCode.Conflict or (int)HttpStatusCode.TooManyRequests || status is < 400 or >= 500)
            return RefundCreation.Unknown($"Stripe answered {status}.");
        return RefundCreation.Refused(string.IsNullOrEmpty(code) ? $"code {status}" : code);
    }

    private static RefundInfo RefundOf(Refund refund) => new(refund.Id,
        refund.Status switch
        {
            "succeeded" => RefundStatus.Succeeded,
            "failed" => RefundStatus.Failed,
            "canceled" => RefundStatus.Canceled,
            "requires_action" => RefundStatus.RequiresAction,
            _ => RefundStatus.Pending,
        },
        refund.Amount, refund.FailureReason);

    /// <summary>409 means another request with the same key is still running; other 4xx are definite refusals; the rest is unknown.</summary>
    private static SessionCreation CreationOutcome(Exception e)
    {
        if (e is StripeException stripe)
        {
            var status = (int)stripe.HttpStatusCode;
            if (status == (int)HttpStatusCode.Conflict)
                return SessionCreation.KeyInUse();
            if (status is >= 400 and < 500)
                return SessionCreation.Refused($"Stripe refused the request ({status}, {ErrorCodeOf(e)}).");
            return SessionCreation.Unknown($"Stripe answered {status}.");
        }

        return SessionCreation.Unknown(e.GetType().Name);
    }

    private static bool IsCallerCancel(Exception e, CancellationToken ct) => e is OperationCanceledException && ct.IsCancellationRequested;

    private static int StatusOf(Exception e) => e is StripeException s ? (int)s.HttpStatusCode : 0;

    private static string? ErrorCodeOf(Exception e) => e is StripeException s ? s.StripeError?.Code ?? s.StripeError?.Type : e.GetType().Name;

    /// <summary>The client reference is our booking id; anything else names no booking.</summary>
    private static int? BookingIdOf(string? reference) =>
        int.TryParse(reference, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;
}
