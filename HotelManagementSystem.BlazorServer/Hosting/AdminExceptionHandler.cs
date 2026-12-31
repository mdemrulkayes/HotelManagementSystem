#nullable enable
using System;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;
using HotelManagementSystem.Hosting;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.BlazorServer.Hosting;

/// <summary>Failures of an HTTP request. Failures inside a circuit go to <see cref="ReferencedErrorBoundary"/>.</summary>
public sealed class AdminExceptionHandler : IExceptionHandler
{
    private static readonly EventId UnhandledFailure = new(5000, nameof(UnhandledFailure));

    private readonly ILogger<AdminExceptionHandler> _logger;

    public AdminExceptionHandler(ILogger<AdminExceptionHandler> logger) => _logger = logger;

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception,
        CancellationToken cancellationToken)
    {
        var referenceId = ReferenceId.For(httpContext);
        _logger.LogError(UnhandledFailure, exception, "Unhandled failure {ReferenceId} on {Method} {Path}",
            referenceId, httpContext.Request.Method, httpContext.Request.Path.Value);

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        httpContext.Response.ContentType = "text/html; charset=utf-8";
        await httpContext.Response.WriteAsync(
            "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Error</title></head><body>"
            + "<h1>Something went wrong.</h1>"
            + $"<p>Reference: {HtmlEncoder.Default.Encode(referenceId)}</p>"
            + "</body></html>", cancellationToken);
        return true;
    }
}
