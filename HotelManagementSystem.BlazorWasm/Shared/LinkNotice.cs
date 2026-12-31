using Common.Contracts.Accounts;

namespace HotelManagementSystem.BlazorWasm.Shared;

/// <summary>Why a sign-in was not connected to the earlier bookings (ux.md G9). Never promises an email.</summary>
public static class LinkNotice
{
    public static string Explain(Me me) => me.LinkStatus == LinkStatus.EmailUnverified
        ? $"Your email address isn't verified with {me.ProviderName}. Ask the hotel to verify it, then sign in again."
        : "That account is linked to a different sign-in. Sign in the way you did before, or ask the hotel for help.";
}
