#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Business.Accounts;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using HotelManagementSystem.Hosting;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.Api.Infrastructure.Errors;

public static class ErrorHandlingExtensions
{
    /// <summary>problem+json with <c>code</c> and <c>referenceId</c>; no exception text leaves the server.</summary>
    public static IServiceCollection AddHmsErrorHandling(this IServiceCollection services)
    {
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
            Problems.Enrich(context.ProblemDetails, context.HttpContext));
        services.AddExceptionHandler<GlobalExceptionHandler>();
        return services;
    }
}

public static class Problems
{
    public const string ServerErrorText = "Something went wrong.";

    public static void Enrich(ProblemDetails problem, HttpContext context)
    {
        var status = problem.Status ?? context.Response.StatusCode;
        var code = status switch
        {
            StatusCodes.Status400BadRequest => ErrorCodes.ValidationFailed,
            StatusCodes.Status401Unauthorized => ErrorCodes.Unauthenticated,
            StatusCodes.Status403Forbidden => ErrorCodes.Forbidden,
            StatusCodes.Status404NotFound => ErrorCodes.NotFound,
            StatusCodes.Status500InternalServerError => ErrorCodes.ServerError,
            _ => null,
        };

        // A signed-in person without an account is told so rather than "forbidden" (architecture 4.5).
        if (status == StatusCodes.Status403Forbidden
            && context.User.FindFirst(AccountClaims.Link)?.Value is { } link && link != nameof(LinkStatus.Ok))
            code = ErrorCodes.AccountNotLinked;

        if (code is not null)
            problem.Extensions.TryAdd("code", code);

        problem.Extensions["referenceId"] = ReferenceId.For(context);
    }
}

public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private static readonly EventId UnhandledFailure = new(5000, nameof(UnhandledFailure));

    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) => _logger = logger;

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception,
        CancellationToken cancellationToken)
    {
        var referenceId = ReferenceId.For(httpContext);
        var appException = exception as AppException;
        var status = exception switch
        {
            AppException app => StatusFor(app.Code),
            BadHttpRequestException badRequest => badRequest.StatusCode,
            _ => StatusCodes.Status500InternalServerError,
        };

        if (status >= StatusCodes.Status500InternalServerError)
        {
            // Path only: query strings can carry tokens.
            _logger.LogError(UnhandledFailure, exception, "Unhandled failure {ReferenceId} on {Method} {Path}",
                referenceId, httpContext.Request.Method, httpContext.Request.Path.Value);
        }

        var message = appException?.Message
            ?? (status >= StatusCodes.Status500InternalServerError
                ? Problems.ServerErrorText
                : "The request could not be read.");

        var problem = new ProblemDetails { Status = status, Detail = message };
        if (appException is not null)
            problem.Extensions["code"] = appException.Code;
        if (appException?.Errors is { } errors)
            problem.Extensions["errors"] = errors;
        if (appException?.BookingId is { } bookingId)
            problem.Extensions["bookingId"] = bookingId;
        if (appException?.CurrentStatus is { } currentStatus)
            // The same camelCase word as the contract enum, whatever the serializer options of the host.
            problem.Extensions["currentStatus"] = char.ToLowerInvariant(currentStatus.ToString()[0]) + currentStatus.ToString()[1..];
        Problems.Enrich(problem, httpContext);
        // The clients written before the new contract read "errorMessage". Remove with them (slices 1 and 2).
        problem.Extensions["errorMessage"] = status >= StatusCodes.Status500InternalServerError
            ? $"{message} Reference: {referenceId}"
            : message;

        await TypedResults.Problem(problem).ExecuteAsync(httpContext);
        return true;
    }

    /// <summary>The status of each code, as the API contract lists them.</summary>
    internal static int StatusFor(string code) => code switch
    {
        ErrorCodes.ValidationFailed or ErrorCodes.InvalidSignature => StatusCodes.Status400BadRequest,
        ErrorCodes.Unauthenticated => StatusCodes.Status401Unauthorized,
        ErrorCodes.Forbidden or ErrorCodes.AccountNotLinked => StatusCodes.Status403Forbidden,
        ErrorCodes.NotFound => StatusCodes.Status404NotFound,
        ErrorCodes.RoomUnavailable or ErrorCodes.OwnHoldExists or ErrorCodes.StatusChanged
            or ErrorCodes.NotAllowed or ErrorCodes.AlreadyReviewed => StatusCodes.Status409Conflict,
        ErrorCodes.PaymentUnavailable => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError,
    };
}
