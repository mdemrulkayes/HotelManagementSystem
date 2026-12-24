using System;
using Common.Contracts.Bookings;

namespace Business.Bookings;

public sealed record BookingRow(int Id, string Reference, string GuestName, string HotelName, string RoomName,
    DateOnly CheckIn, DateOnly CheckOut, decimal Subtotal, decimal Tax, decimal Total, BookingStatus Status,
    RefundState RefundState, bool NeedsReview, string? ReviewNote);
