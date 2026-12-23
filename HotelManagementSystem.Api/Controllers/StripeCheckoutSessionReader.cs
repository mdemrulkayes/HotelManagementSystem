using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Business.Bookings;
using Business.Shared;
using Common.Contracts.Shared;
using Microsoft.Extensions.Configuration;
using Stripe;
using Stripe.Checkout;

namespace HotelManagementSystem.Api.Controllers;

/// <summary>Temporary: slice 4 replaces it with the payment gateway.</summary>
public sealed class StripeCheckoutSessionReader(IConfiguration configuration) : ICheckoutSessionReader
{
    private const string UnavailableText = "Payment is not available right now. Please try again later.";

    public async Task<CheckoutSessionState?> GetAsync(string sessionId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(configuration["Stripe:ApiKey"]))
            throw new AppException(ErrorCodes.PaymentUnavailable, UnavailableText);

        try
        {
            var session = await new SessionService().GetAsync(sessionId, cancellationToken: ct);
            return new CheckoutSessionState(session.Id, session.ClientReferenceId, session.PaymentStatus,
                session.AmountTotal, session.Currency);
        }
        catch (StripeException e) when (e.HttpStatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        catch (Exception e) when (e is StripeException or HttpRequestException
            || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new AppException(ErrorCodes.PaymentUnavailable, UnavailableText, e);
        }
    }
}
