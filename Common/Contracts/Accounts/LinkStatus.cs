using System.Text.Json.Serialization;

namespace Common.Contracts.Accounts;

/// <summary>Whether the signed-in person has an account here (architecture 4.5).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LinkStatus>))]
public enum LinkStatus
{
    [JsonStringEnumMemberName("ok")] Ok,
    [JsonStringEnumMemberName("emailUnverified")] EmailUnverified,
    [JsonStringEnumMemberName("linkedElsewhere")] LinkedElsewhere,
}
