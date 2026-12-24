using System;

namespace Business.Shared;

/// <summary>
/// The booking rules that exist once (architecture 2.2, 6.1): price, availability, what a booking may do, and every
/// change of its status or refund state, including the first one, each with its <c>BookingStatusChanges</c> row. The
/// files of this class are <c>BookingRules.*.cs</c>. An architecture test allows only this class to set a booking's
/// status or refund state.
/// </summary>
public static partial class BookingRules
{
    /// <summary>The only currency; checkout charges in US dollars.</summary>
    public const string Currency = "USD";

    /// <summary>The currency as the payment provider writes it.</summary>
    public const string ProviderCurrency = "usd";

    /// <summary>A stay is 1 to this many nights (FR-1).</summary>
    public const int MaxNights = 30;

    /// <summary>How long a Pending booking blocks its dates (FR-6).</summary>
    public static readonly TimeSpan HoldDuration = TimeSpan.FromMinutes(30);

    /// <summary>
    /// How long after the hold the provider's session stays payable. The provider needs at least 30 minutes after
    /// creation, so the session outlives the hold and the system expires it itself (architecture 6.3).
    /// </summary>
    public static readonly TimeSpan SessionGrace = TimeSpan.FromMinutes(5);

    /// <summary>The only price calculation. Tax is rounded to cents, half away from zero.</summary>
    public static StayPrice Price(decimal nightlyRate, int nights, decimal taxPercent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(nights);
        var subtotal = nightlyRate * nights;
        var tax = Math.Round(subtotal * taxPercent / 100m, 2, MidpointRounding.AwayFromZero);
        return new StayPrice(nightlyRate, nights, subtotal, taxPercent, tax, subtotal + tax);
    }

    /// <summary>An amount in cents, the unit of the payment provider.</summary>
    public static long ToCents(decimal amount) =>
        decimal.ToInt64(Math.Round(amount * 100m, MidpointRounding.AwayFromZero));

    /// <summary>The reference people see and say: <c>HB-000042</c>.</summary>
    public static string Reference(int bookingId) => $"HB-{bookingId:D6}";

    /// <summary>Whole nights of a stay; never negative, because legacy rows may have reversed dates.</summary>
    public static int Nights(DateOnly checkIn, DateOnly checkOut) => Math.Max(0, checkOut.DayNumber - checkIn.DayNumber);
}
