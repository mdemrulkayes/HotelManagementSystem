using System.Text.Json.Serialization;

namespace Common.Contracts.Bookings;

/// <summary>
/// The status of a booking as the API shows it (architecture 5.4). The stored enum <c>DataAccess.Data.BookingStatus</c>
/// has the same members plus <c>Unmapped</c>, which exists only between the Bookings migration and the upgrade step.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<BookingStatus>))]
public enum BookingStatus
{
    [JsonStringEnumMemberName("pending")] Pending,
    [JsonStringEnumMemberName("confirmed")] Confirmed,
    [JsonStringEnumMemberName("checkedIn")] CheckedIn,
    [JsonStringEnumMemberName("checkedOut")] CheckedOut,
    [JsonStringEnumMemberName("cancelled")] Cancelled,
    [JsonStringEnumMemberName("expired")] Expired,
}
