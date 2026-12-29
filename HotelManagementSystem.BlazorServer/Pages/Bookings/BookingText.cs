using System;
using System.Globalization;
using Common.Contracts.Bookings;

namespace HotelManagementSystem.BlazorServer.Pages.Bookings;

/// <summary>The words and formats of the booking pages, so the list and the detail agree.</summary>
internal static class BookingText
{
    public const string NotRecorded = "Not recorded";

    public static string Status(BookingStatus status) => status switch
    {
        BookingStatus.CheckedIn => "Checked in",
        BookingStatus.CheckedOut => "Checked out",
        _ => status.ToString(),
    };

    public static string Refund(RefundState state) => state switch
    {
        RefundState.Pending => "Refund pending",
        RefundState.Refunded => "Refunded",
        RefundState.Failed => "Refund failed",
        _ => "None",
    };

    public static string StatusBadge(BookingStatus status) => status switch
    {
        BookingStatus.Confirmed or BookingStatus.CheckedIn => "badge-success",
        BookingStatus.Pending => "badge-warning",
        _ => "badge-neutral",
    };

    public static string RefundBadge(RefundState state) => state switch
    {
        RefundState.Refunded => "badge-success",
        RefundState.Pending or RefundState.Failed => "badge-warning",
        _ => "badge-neutral",
    };

    public static string Email(Business.Bookings.EmailOutcome outcome) => outcome switch
    {
        Business.Bookings.EmailOutcome.Sent => "Sent",
        Business.Bookings.EmailOutcome.Pending => "Waiting to be sent",
        Business.Bookings.EmailOutcome.Failed => "Failed",
        Business.Bookings.EmailOutcome.Off => "Not sent: email is off",
        _ => "Not due",
    };

    public static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture) + " USD";

    public static string Date(DateOnly date) => date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    public static string Stay(DateOnly checkIn, DateOnly checkOut) =>
        checkOut < checkIn ? $"{Date(checkIn)} to {Date(checkOut)} (dates invalid)" : $"{Date(checkIn)} to {Date(checkOut)}";

    public static string Moment(DateTime utc) => utc.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) + " UTC";

    public static string OrNotRecorded(string? value) => string.IsNullOrWhiteSpace(value) ? NotRecorded : value;
}
