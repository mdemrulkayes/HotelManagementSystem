using System;

namespace Common.Contracts.Bookings;

/// <summary>
/// One booking in the caller's list (E10) and the answer of cancelling (E14). A Pending booking whose hold has lapsed is
/// reported as <see cref="BookingStatus.Expired"/>. Migrated bookings may have no <see cref="Guests"/>,
/// <see cref="NightlyRate"/> or <see cref="CreatedAt"/>. <see cref="CancelByDate"/> is the last day the guest may cancel
/// without the hotel's help, in the hotel's time zone; <see cref="CancelBlockedReason"/> explains a false
/// <see cref="CanCancel"/>. Reviews arrive with slice 6: until then <see cref="CanReview"/> is false.
/// </summary>
public sealed record MyBooking(int BookingId, string Reference, int RoomId, string RoomName, string HotelName,
    string? ImageUrl, DateOnly CheckIn, DateOnly CheckOut, int? Guests, int Nights, decimal? NightlyRate,
    decimal Subtotal, decimal TaxPercent, decimal Tax, decimal Total, string Currency, BookingStatus Status,
    RefundState RefundState, bool PaymentReceived, DateTime? HoldExpiresAt, bool CanCancel, DateOnly CancelByDate,
    string? CancelBlockedReason, bool CanReview, string? ReviewBlockedReason, int? ReviewStars, DateTime? CreatedAt);
