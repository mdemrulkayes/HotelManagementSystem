#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Business.Payments;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.Api.Workers;

/// <summary>
/// The hold worker (architecture 6.5): every 30 seconds refundss a small batch of lapsed holds and expired bookings, which
/// also covers a lost webhook. One failing booking never stops the others; a failing round never stops the worker.
/// The design assumes one API instance. It holds no booking rules.
/// </summary>
public sealed class RefundWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<RefundWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);
    public const int BatchSize = 10;

    private int _cursor;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await RunOnceAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Clean stop.
        }
    }

    /// <summary>One round. Never throws except when cancelled.</summary>
    public async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var refunds = scope.ServiceProvider.GetRequiredService<ProcessRefund>();
            IReadOnlyList<int> due = await refunds.DueAsync(_cursor, BatchSize, ct);
            // A booking the provider keeps failing for must not hide the ones after it: move on, wrap at the end.
            _cursor = due.Count < BatchSize ? 0 : due[^1];
            foreach (var id in due)
            {
                try
                {
                    await refunds.HandleAsync(id, ct);
                }
                catch (Exception e) when (!ct.IsCancellationRequested)
                {
                    logger.LogError(e, "Refunding booking {BookingId} failed; the others continue", id);
                }
            }
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            logger.LogError(e, "The refund worker round failed; it tries again at the next interval");
        }
    }
}
