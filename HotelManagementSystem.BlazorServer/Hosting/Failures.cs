using System;
using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.BlazorServer.Hosting;

/// <summary>Logs a failure under a reference id, so that the person sees the id and never the exception.</summary>
public static class Failures
{
    public const string Text = "Something went wrong on our side. Try again.";

    private static readonly EventId UnhandledFailure = new(5000, nameof(UnhandledFailure));

    public static string Report(ILogger logger, Exception exception, string action)
    {
        var referenceId = ActivityTraceId.CreateRandom().ToString();
        logger.LogError(UnhandledFailure, exception, "Unhandled failure {ReferenceId} while {Action}", referenceId, action);
        return referenceId;
    }
}
