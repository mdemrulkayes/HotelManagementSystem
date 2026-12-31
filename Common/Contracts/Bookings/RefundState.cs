using System.Text.Json.Serialization;

namespace Common.Contracts.Bookings;

/// <summary>Refund state as the API shows it; separate from <see cref="BookingStatus"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RefundState>))]
public enum RefundState
{
    [JsonStringEnumMemberName("none")] None,
    [JsonStringEnumMemberName("pending")] Pending,
    [JsonStringEnumMemberName("refunded")] Refunded,
    [JsonStringEnumMemberName("failed")] Failed,
}
