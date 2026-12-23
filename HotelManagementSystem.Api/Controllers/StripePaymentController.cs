using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Business.Accounts;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Stripe;
using Stripe.Checkout;

namespace HotelManagementSystem.Api.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Policy = AuthPolicies.Guest)]
    public class StripePaymentController : ControllerBase
    {
        private const string UnavailableText = "Payment is not available right now. Please try again later.";

        private readonly IConfiguration _configuration;

        public StripePaymentController(IConfiguration configuration)
        {
            _configuration = configuration;
        }

        [HttpPost]
        [ProducesResponseType<StripeSessionDTO>(200)]
        [ProducesResponseType<ProblemDetails>(503)]
        public async Task<IActionResult> Create(StripePaymentDTO payment, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(_configuration["Stripe:ApiKey"]))
            {
                throw new AppException(ErrorCodes.PaymentUnavailable, UnavailableText);
            }

            var domain = _configuration["WasmUrl"];

            var options = new SessionCreateOptions
            {
                AllowedPaymentMethodTypes = new List<string>
                {
                    "card",
                },
                LineItems = new List<SessionLineItemOptions>
                {
                    new SessionLineItemOptions
                    {
                        PriceData = new SessionLineItemPriceDataOptions
                        {
                            UnitAmount = payment.Amount * 100, // to convert cent
                            Currency = "usd",
                            ProductData = new SessionLineItemPriceDataProductDataOptions
                            {
                                Name = payment.ProductName,
                            },
                        },
                        Quantity = 1,
                    },
                },
                Mode = "payment",
                // Verification accepts a session only for the account that opened it.
                ClientReferenceId = AccountClaims.RequireActor(User).UserId,
                SuccessUrl = domain + "/success-payment?session_id={CHECKOUT_SESSION_ID}",
                CancelUrl = domain + "/failed-payment",
            };

            Session session;
            try
            {
                session = await new SessionService().CreateAsync(options, cancellationToken: cancellationToken);
            }
            catch (System.Exception e) when (e is StripeException or HttpRequestException
                || (e is System.OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                throw new AppException(ErrorCodes.PaymentUnavailable, UnavailableText, e);
            }

            return Ok(new StripeSessionDTO(session.Id, session.Url));
        }
    }
}
