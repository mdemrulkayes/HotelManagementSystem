using System;
using System.Threading;
using System.Threading.Tasks;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DataAccess.Setup;

internal static class UpgradeStepExecutor
{
    /// <summary>
    /// Runs the step once, in its own transaction. The application lock makes a second setup running at the same
    /// time wait and then find the step recorded.
    /// </summary>
    public static async Task RunAsync(IUpgradeStep step, CoreDbContext db, TimeProvider time, ILogger logger,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            """
            DECLARE @result int;
            EXEC @result = sp_getapplock @Resource = N'hms-upgrade-step', @LockMode = N'Exclusive',
                @LockOwner = N'Transaction', @LockTimeout = 600000;
            IF @result < 0 THROW 50000, N'The upgrade step lock was not granted.', 1;
            """, cancellationToken);

        var name = step.Name;
        if (await db.UpgradeRuns.AnyAsync(run => run.Step == name, cancellationToken))
            return;

        var report = await step.RunAsync(db, cancellationToken);
        if (report is null)
        {
            logger.LogInformation("Upgrade step {Step} did not apply", name);
        }
        else
        {
            db.UpgradeRuns.Add(new UpgradeRun
            {
                Step = name,
                CompletedUtc = time.GetUtcNow().UtcDateTime,
                Report = report,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (report is not null)
            logger.LogInformation("Upgrade step {Step} completed", name);
    }
}
