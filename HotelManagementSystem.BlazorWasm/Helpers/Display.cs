using System.Globalization;

namespace HotelManagementSystem.BlazorWasm.Helpers;

/// <summary>Money and counts as ux.md writes them.</summary>
public static class Display
{
    public static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture) + " USD";

    /// <summary>An amount from the API with its own currency code.</summary>
    public static string Money(decimal amount, string currency) =>
        amount.ToString("0.00", CultureInfo.InvariantCulture) + " " + currency;

    public static string Count(int number, string noun) => number == 1 ? $"1 {noun}" : $"{number} {noun}s";
}
