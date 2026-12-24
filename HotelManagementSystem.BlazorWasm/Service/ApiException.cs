using System.Net;
using Common.Contracts.Bookings;

namespace HotelManagementSystem.BlazorWasm.Service;

/// <summary>A failed API call. <see cref="Exception.Message"/> is always text meant for the user.</summary>
public sealed class ApiException(string message, HttpStatusCode? status = null, string? referenceId = null,
    Exception? innerException = null, string? code = null, int? bookingId = null,
    IReadOnlyDictionary<string, string[]>? fieldErrors = null, BookingStatus? currentStatus = null)
    : Exception(message, innerException)
{
    public HttpStatusCode? Status { get; } = status;
    public string? ReferenceId { get; } = referenceId;

    /// <summary>The API's error code (<c>ErrorCodes</c>), when the answer had one.</summary>
    public string? Code { get; } = code;

    /// <summary>Only for <c>own_hold_exists</c>: the caller's live hold.</summary>
    public int? BookingId { get; } = bookingId;

    /// <summary>Messages by camelCase field name, only for <c>validation_failed</c>.</summary>
    public IReadOnlyDictionary<string, string[]> FieldErrors { get; } = fieldErrors ?? new Dictionary<string, string[]>();

    public BookingStatus? CurrentStatus { get; } = currentStatus;

    public bool Is(string errorCode) => Code == errorCode;
}
