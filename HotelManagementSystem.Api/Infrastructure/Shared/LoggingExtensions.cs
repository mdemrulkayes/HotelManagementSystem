#nullable enable
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.Hosting;

internal static class LoggingExtensions
{
    public static ILoggingBuilder AddHmsJsonConsole(this ILoggingBuilder logging)
    {
        logging.ClearProviders();
        logging.AddJsonConsole(options =>
        {
            options.IncludeScopes = true;
            options.UseUtcTimestamp = true;
            options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
        });
        return logging;
    }
}
