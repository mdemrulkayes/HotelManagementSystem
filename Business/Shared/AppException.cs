using System;
using System.Collections.Generic;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;

namespace Business.Shared;

/// <summary>
/// A failure the user may be told about. <see cref="Code"/> is one of <see cref="ErrorCodes"/> and the message is shown
/// to the user as it is, so it never carries technical or personal detail. That belongs in the inner exception, which
/// is only logged.
/// </summary>
public class AppException : Exception
{
    public AppException(string code, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        Code = code;
    }

    public string Code { get; }

    /// <summary>camelCase field name to messages, only for <see cref="ErrorCodes.ValidationFailed"/>.</summary>
    public IReadOnlyDictionary<string, string[]>? Errors { get; init; }

    /// <summary>Only for <see cref="ErrorCodes.OwnHoldExists"/>.</summary>
    public int? BookingId { get; init; }

    /// <summary>The booking's status now, only for <see cref="ErrorCodes.StatusChanged"/> and <see cref="ErrorCodes.NotAllowed"/>.</summary>
    public BookingStatus? CurrentStatus { get; init; }
}
