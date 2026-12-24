using System;

namespace Common.Contracts.Rooms;

/// <summary>Query of E7: <c>checkIn, checkOut, guests</c>. A missing value is a validation error naming the field.</summary>
public sealed record StayQuery(DateOnly? CheckIn, DateOnly? CheckOut, int? Guests);
