using System;

namespace Common.Contracts.Bookings;

/// <summary>
/// One booking of the caller (E11 to E13). <see cref="PaymentReceived"/> is true only after verification with Stripe.
/// A Pending booking whose hold has lapsed is reported as <see cref="BookingStatus.Expired"/>. <see cref="HoldExpiresAt"/>
/// and <see cref="PaymentUrl"/> are present only while the hold is live.
/// </summary>
public sealed record BookingResult(int BookingId, string Reference, BookingStatus Status, RefundState RefundState,
    bool PaymentReceived, DateTime? HoldExpiresAt, string? PaymentUrl, int RoomId, string RoomName, string HotelName,
    DateOnly CheckIn, DateOnly CheckOut, int? Guests, int Nights, decimal? NightlyRate, decimal Subtotal,
    decimal TaxPercent, decimal Tax, decimal Total, string Currency, bool CanReview = false, int? ReviewStars = null);
