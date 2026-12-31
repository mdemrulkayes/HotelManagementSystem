using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace DataAccess.Setup;

internal sealed class SetupRunner : ISetupRunner
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(10);

    private readonly IDbContextFactory<CoreDbContext> _contexts;
    private readonly IEnumerable<IUpgradeStep> _steps;
    private readonly IConfiguration _configuration;
    private readonly TimeProvider _time;
    private readonly ILogger<SetupRunner> _logger;

    public SetupRunner(IDbContextFactory<CoreDbContext> contexts, IEnumerable<IUpgradeStep> steps,
        IConfiguration configuration, TimeProvider time, ILogger<SetupRunner> logger)
    {
        _contexts = contexts;
        _steps = steps;
        _configuration = configuration;
        _time = time;
        _logger = logger;
    }

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var options = SetupOptions.From(_configuration);
        var stage = "configuration";
        // Set once an existing database with data is about to change, for the recovery hint.
        var upgrading = false;
        try
        {
            await using var db = await CreateContextAsync(cancellationToken);
            var connectionString = db.Database.GetConnectionString();
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                _logger.LogError("Setting 'ConnectionStrings:DBCS' is required.");
                return SetupExitCode.Failed;
            }

            var database = db.Database.GetDbConnection().Database;
            if (string.IsNullOrWhiteSpace(database))
            {
                _logger.LogError("Setting 'ConnectionStrings:DBCS' must name a database.");
                return SetupExitCode.Failed;
            }

            stage = "wait for SQL Server";
            var exists = await SqlServerWait.UntilReadyAsync(connectionString, options.ServerWait, _time, _logger,
                cancellationToken);

            stage = "backup check";
            var pending = exists
                ? (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList()
                : db.Database.GetMigrations().ToList();
            if (exists
                && pending.Count > 0
                && await BackupGuard.HoldsDataAsync(db, cancellationToken))
            {
                if (!options.BackupConfirmed)
                {
                    var message = "The database holds data and must be upgraded. Nothing was changed. "
                        + "Back it up first:\n" + BackupGuard.BackupCommand(database, _time.GetUtcNow()) + "\n"
                        + "Then run setup again with Upgrade__BackupConfirmed=true (start.ps1 -BackupConfirmed).";
                    _logger.LogError("{BackupRequired}", message);
                    // Also as plain text: the JSON log escapes the quotes, so the command could not be copied.
                    await Console.Error.WriteLineAsync(message);
                    return SetupExitCode.BackupRequired;
                }

                upgrading = true;
            }

            stage = "migrate";
            if (pending.Count > 0)
            {
                stage = $"migrate ({string.Join(", ", pending)})";
                _logger.LogInformation("Applying migrations {Migrations}", string.Join(", ", pending));
            }

            // Creates an absent database, and takes EF Core's migration lock.
            await db.Database.MigrateAsync(cancellationToken);

            foreach (var step in _steps)
            {
                stage = $"upgrade step '{step.Name}'";
                // A context of its own, so that no tracked entity of a failed or earlier step is saved.
                await using var stepDb = await CreateContextAsync(cancellationToken);
                await UpgradeStepExecutor.RunAsync(step, stepDb, _time, _logger, cancellationToken);
            }

            stage = "upgrade report";
            await UpgradeReport.WriteAsync(db, options.ReportPath, _logger, cancellationToken);

            _logger.LogInformation("Database setup completed");
            return SetupExitCode.Success;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(exception, "Database setup failed at {Stage}", stage);
            if (upgrading)
                _logger.LogError(
                    "Finished parts are skipped on the next run. To go back instead, restore the backup taken "
                    + "before this upgrade.");
            return SetupExitCode.Failed;
        }
    }

    private async Task<CoreDbContext> CreateContextAsync(CancellationToken cancellationToken)
    {
        var db = await _contexts.CreateDbContextAsync(cancellationToken);
        if (db.Database.IsRelational())
            db.Database.SetCommandTimeout(CommandTimeout);
        return db;
    }
}
