using System;

namespace HotelManagementSystem.BlazorServer.Services;

/// <summary>A failed account call. <see cref="Exception.Message"/> is always text for the user.</summary>
public sealed class AccountException(string message, string? referenceId = null) : Exception(message)
{
    public string? ReferenceId { get; } = referenceId;
}
