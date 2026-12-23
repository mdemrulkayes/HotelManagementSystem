#nullable enable
using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace HotelManagementSystem.Hosting;

/// <summary>The trace id of the request. It is on every response, in every error body and in the log.</summary>
internal static class ReferenceId
{
    public const string Header = "X-Reference-Id";

    public static string For(HttpContext context) =>
        Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;

    public static IApplicationBuilder UseReferenceId(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            var id = For(context);
            context.Response.OnStarting(() =>
            {
                context.Response.Headers[Header] = id;
                return System.Threading.Tasks.Task.CompletedTask;
            });
            return next(context);
        });
}
