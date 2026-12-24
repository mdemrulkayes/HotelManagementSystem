using System;

namespace Common.Contracts.Rooms;

/// <summary>
/// Answer of E7. <see cref="Available"/> is true and <see cref="ActiveHold"/> is set when the caller holds exactly this
/// room and these dates; the amounts are then those fixed on the hold. <see cref="CancelByDate"/> is check-in minus
/// the window; <see cref="CanCancelOnline"/> is <c>HotelToday &lt;= CancelByDate</c>.
/// </summary>
public sealed record Quote(int RoomId, DateOnly CheckIn, DateOnly CheckOut, int Guests, bool Available, int Nights,
    decimal NightlyRate, decimal Subtotal, decimal TaxPercent, decimal Tax, decimal Total, string Currency,
    int CancellationWindowDays, DateOnly CancelByDate, bool CanCancelOnline, ActiveHold? ActiveHold,
    DateOnly HotelToday);
