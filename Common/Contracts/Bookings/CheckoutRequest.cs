using System;

namespace Common.Contracts.Bookings;

/// <summary>
/// Body of E9. Nothing else is read: who books, the rate, tax, amounts and status come from the server, and any other
/// property a caller sends is ignored.
/// </summary>
public sealed record CheckoutRequest(int RoomId, DateOnly CheckIn, DateOnly CheckOut, int Guests);
