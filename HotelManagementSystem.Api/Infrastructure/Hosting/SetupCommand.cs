#nullable enable
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DataAccess.Setup;
using HotelManagementSystem.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.Api.Infrastructure.Hosting;

/// <summary>
/// <c>--setup</c>: runs the database setup once and exits. The web server is never started, so only the database
/// settings are needed.
/// </summary>
public static class SetupCommand
{
    public const string Switch = "--setup";

    public static async Task<int> RunAsync(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args.Where(a => a != Switch).ToArray());
        builder.Logging.AddHmsJsonConsole();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddHmsDatabase();
        builder.Services.AddDatabaseSetup();

        await using var app = builder.Build();
        using var stopping = new CancellationTokenSource();

        void Cancel(PosixSignalContext context)
        {
            context.Cancel = true;
            stopping.Cancel();
        }

        using var sigInt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Cancel);
        using var sigTerm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Cancel);

        return await ExecuteAsync(app.Services, stopping.Token);
    }

    public static async Task<int> ExecuteAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SetupCommand));
        try
        {
            await using var scope = services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ISetupRunner>().RunAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Database setup was cancelled");
            return 1;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Database setup failed");
            return 1;
        }
    }
}
