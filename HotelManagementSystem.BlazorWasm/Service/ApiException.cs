using System.Net;

namespace HotelManagementSystem.BlazorWasm.Service;

/// <summary>A failed API call. <see cref="Exception.Message"/> is always text meant for the user.</summary>
public sealed class ApiException(string message, HttpStatusCode? status = null, string? referenceId = null,
    Exception? innerException = null) : Exception(message, innerException)
{
    public HttpStatusCode? Status { get; } = status;
    public string? ReferenceId { get; } = referenceId;
}
