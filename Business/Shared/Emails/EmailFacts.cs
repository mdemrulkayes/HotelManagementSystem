using System;

namespace Business.Shared.Emails;

/// <summary>What a booking email says, read from the booking when it is sent. Texts take nothing else.</summary>
public sealed record EmailFacts(string Reference, string GuestName, string HotelName, string RoomName, DateOnly CheckIn,
    DateOnly CheckOut, int? Guests, decimal Subtotal, decimal TaxPercent, decimal Tax, decimal Total, bool RefundRequested);
