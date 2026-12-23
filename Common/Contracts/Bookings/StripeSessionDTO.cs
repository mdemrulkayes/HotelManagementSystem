namespace Common.Contracts.Bookings;

/// <summary>A created checkout session. The guest site sends the browser to <see cref="Url"/>.</summary>
public sealed record StripeSessionDTO(string SessionId, string Url);
