using System;

namespace Business.Shared;

/// <summary>
/// The booking rules that exist once (architecture 6.1). Slice 3 holds only <see cref="Price"/>, which room search and
/// room details already need; availability and status changes arrive with bookings in slice 4.
/// </summary>
public static class BookingRules
{
    /// <summary>The only currency; checkout charges in US dollars.</summary>
    public const string Currency = "USD";

    /// <summary>The only price calculation. Tax is rounded to cents, half away from zero.</summary>
    public static StayPrice Price(decimal nightlyRate, int nights, decimal taxPercent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(nights);
        var subtotal = nightlyRate * nights;
        var tax = Math.Round(subtotal * taxPercent / 100m, 2, MidpointRounding.AwayFromZero);
        return new StayPrice(nightlyRate, nights, subtotal, taxPercent, tax, subtotal + tax);
    }
}
