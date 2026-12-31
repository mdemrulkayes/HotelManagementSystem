using System;

namespace Common.Contracts.Bookings;

/// <summary>Answer of E9: 201 for a new hold, 200 when the caller's own live hold for the same room and dates was resumed.</summary>
public sealed record CheckoutResult(int BookingId, string Reference, string PaymentUrl, DateTime HoldExpiresAt, bool Resumed);
