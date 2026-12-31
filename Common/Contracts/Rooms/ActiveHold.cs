using System;

namespace Common.Contracts.Rooms;

/// <summary>The caller's own live hold for exactly the quoted room and dates.</summary>
public sealed record ActiveHold(int BookingId, DateTime HoldExpiresAt);
