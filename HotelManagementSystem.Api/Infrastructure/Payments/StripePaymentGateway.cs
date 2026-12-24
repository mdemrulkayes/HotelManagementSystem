#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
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
