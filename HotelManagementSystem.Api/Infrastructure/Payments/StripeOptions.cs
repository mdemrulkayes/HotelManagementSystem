#nullable enable
namespace HotelManagementSystem.Api.Infrastructure.Payments;

/// <summary>Settings <c>Stripe:ApiKey</c> and <c>Stripe:WebhookSecret</c> (environment <c>Stripe__ApiKey</c>, <c>Stripe__WebhookSecret</c>). Never logged.</summary>
public sealed class StripeOptions
{
    public const string Section = "Stripe";

    /// <summary>Empty: the app starts, and checkout answers <c>payment_unavailable</c>.</summary>
    public string? ApiKey { get; set; }

    /// <summary>The signing secret of the webhook endpoint. Empty: the webhook answers 503.</summary>
    public string? WebhookSecret { get; set; }
}
