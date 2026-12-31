#nullable enable
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Business.Accounts;
using Business.Bookings;
using Common.Contracts.Accounts;
using Business.Payments;
using Business.Shared;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;
using HotelManagementSystem.Api.Infrastructure.Payments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;

namespace HotelManagementSystem.Api.Controllers;

/// <summary>E12, E13 and the Stripe webhook E16.</summary>
[Route("api")]
[ApiController]
public sealed class PaymentsController(ILogger<PaymentsController> logger) : ControllerBase
{
    /// <summary>A Stripe event is a few kilobytes; anything larger is not one.</summary>
    internal const int MaxBodyBytes = 256 * 1024;

    private static readonly string[] RefundEvents = ["refund.updated", "refund.failed", "charge.refunded"];

    private static readonly string[] SessionEvents = ["checkout.session.completed", "checkout.session.async_payment_succeeded"];

    /// <summary>Asks Stripe about the caller's own booking and confirms it if paid (E12). 503 when Stripe cannot be asked.</summary>
    [HttpPost("bookings/{id:int}/check-payment")]
    [Authorize(Policy = AuthPolicies.Guest)]
    [ProducesResponseType<BookingResult>(200)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(503)]
    public async Task<BookingResult> CheckPayment(int id, [FromServices] CheckPayment check, [FromServices] GetBooking get,
        CancellationToken cancellationToken)
    {
        var actor = AccountClaims.RequireActor(User);
        await check.HandleAsync(actor, id, cancellationToken);
        return await get.HandleAsync(actor, id, cancellationToken);
    }

    /// <summary>The guest left the payment page (E13): the booking is released, or confirmed if it turns out paid.</summary>
    [HttpPost("bookings/{id:int}/abandon")]
    [Authorize(Policy = AuthPolicies.Guest)]
    [ProducesResponseType<BookingResult>(200)]
    [ProducesResponseType<ProblemDetails>(404)]
    public async Task<BookingResult> Abandon(int id, [FromServices] AbandonCheckout abandon, [FromServices] GetBooking get,
        CancellationToken cancellationToken)
    {
        var actor = AccountClaims.RequireActor(User);
        await abandon.HandleAsync(actor, id, cancellationToken);
        return await get.HandleAsync(actor, id, cancellationToken);
    }

    /// <summary>
    /// Stripe's notice (E16). The signature is checked with Stripe.net over the raw body; only the session id is taken from
    /// it and the session is read again from Stripe. 400 for a bad or missing signature, 503 when no secret is set, 413 for
    /// a large body. 200 for anything else that retrying would not change; 5xx only when a retry can help.
    /// </summary>
    [HttpPost("payments/stripe-webhook")]
    [AllowAnonymous]
    [ProducesResponseType(200)]
    [ProducesResponseType<ProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(503)]
    public async Task<IActionResult> StripeWebhook([FromServices] IOptions<StripeOptions> options,
        [FromServices] ProcessSession process, [FromServices] RefundNotice refunds, CancellationToken cancellationToken)
    {
        var secret = options.Value.WebhookSecret;
        if (string.IsNullOrWhiteSpace(secret))
            throw new AppException(ErrorCodes.PaymentUnavailable, "Payment notices are not set up.");

        if (Request.ContentLength > MaxBodyBytes)
            return StatusCode(StatusCodes.Status413PayloadTooLarge);
        var body = await ReadBodyAsync(Request.Body, cancellationToken);
        if (body is null)
            return StatusCode(StatusCodes.Status413PayloadTooLarge);

        Event stripeEvent;
        try
        {
            var signature = Request.Headers["Stripe-Signature"].ToString();
            stripeEvent = EventUtility.ConstructEvent(body, signature, secret.Trim(), throwOnApiVersionMismatch: false);
        }
        catch (Exception e) when (e is StripeException or ArgumentException or FormatException or System.Text.Json.JsonException
            or InvalidOperationException)
        {
            // No body, key or header detail in the log.
            logger.LogWarning("A payment notice was refused: the signature or body could not be verified");
            throw new AppException(ErrorCodes.InvalidSignature, "The notice could not be verified.");
        }

        if (Array.IndexOf(RefundEvents, stripeEvent.Type) >= 0)
        {
            // Only a hint to look again: the ids find the booking, and the refund worker reads Stripe itself.
            var (refundId, intentId) = stripeEvent.Data?.Object switch
            {
                Refund refund => (refund.Id, refund.PaymentIntentId),
                Charge charge => ((string?)null, charge.PaymentIntentId),
                _ => ((string?)null, (string?)null),
            };
            await refunds.HandleAsync(refundId, intentId, cancellationToken);
            return Ok();
        }

        if (Array.IndexOf(SessionEvents, stripeEvent.Type) < 0)
        {
            // Everything else is not ours. Nothing to retry.
            logger.LogDebug("Payment notice of type {EventType} ignored", stripeEvent.Type);
            return Ok();
        }

        if (stripeEvent.Data?.Object is not Session { Id: { Length: > 0 } sessionId })
        {
            logger.LogWarning("Payment notice {EventType} carried no session id", stripeEvent.Type);
            return Ok();
        }

        var result = await process.HandleAsync(sessionId, cancellationToken);
        // Stripe retries on 5xx only: ask for it when Stripe could not be read; a database failure throws and gives 500.
        if (result.Outcome == ProcessOutcome.Unavailable)
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        return Ok();
    }

    /// <summary>The body as text, or null when it is larger than the limit. Never reads more than the limit plus one.</summary>
    internal static async Task<string?> ReadBodyAsync(Stream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBodyBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }

        return new UTF8Encoding(false).GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
