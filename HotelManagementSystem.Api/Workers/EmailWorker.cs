#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using HotelManagementSystem.Api.Infrastructure.Email;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.Api.Workers;

/// <summary>
/// Sends the email outbox every 10 seconds (architecture 6.5). It holds no rule: it opens a scope per batch and calls
/// <see cref="EmailOutboxProcessor"/>. A failed batch is logged and the next one runs; a stop ends it between messages.
/// </summary>
public sealed class EmailWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<EmailWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        try
        {
            do
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<EmailOutboxProcessor>().RunOnceAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception e)
                {
                    // Usually the database being away; the next batch tries again.
                    logger.LogError(new EventId(6107, "BatchFailed"), "The email batch failed ({Reason})", e.GetType().Name);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }
}
