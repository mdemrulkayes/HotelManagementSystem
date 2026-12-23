using DataAccess.Data;
using DataAccess.Setup;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace HotelManagementSystem.UnitTests.Setup;

/// <summary>
/// Against a real SQL Server, only when <c>HMS_TEST_SQL</c> holds a server connection string (no database). Each
/// test creates and drops its own <c>HmsDb*</c> database.
/// </summary>
public sealed class SetupSqlServerTests : IAsyncLifetime
{
    private const string LastOldMigration = "20201026110839_AddFacebookUser";

    private readonly string? _server = Environment.GetEnvironmentVariable("HMS_TEST_SQL");
    private readonly string _database = $"HmsDbTest_{Guid.NewGuid():N}";
    private readonly string _reports = Path.Combine(Path.GetTempPath(), $"hms-{Guid.NewGuid():N}");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string ConnectionString =>
        new SqlConnectionStringBuilder(_server) { InitialCatalog = _database }.ConnectionString;

    public ValueTask InitializeAsync()
    {
        Assert.SkipWhen(string.IsNullOrWhiteSpace(_server), "HMS_TEST_SQL is not set.");
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (string.IsNullOrWhiteSpace(_server))
            return;

        SqlConnection.ClearAllPools();
        await using var db = Context();
        await db.Database.EnsureDeletedAsync();
        if (Directory.Exists(_reports))
            Directory.Delete(_reports, recursive: true);
    }

    private CoreDbContext Context() =>
        new(new DbContextOptionsBuilder<CoreDbContext>().UseSqlServer(ConnectionString).Options);

    private ServiceProvider Host(bool confirmed = false, CapturedLog? log = null, params IUpgradeStep[] steps) =>
        SetupHost.Create(ConnectionString, new()
        {
            ["Upgrade:BackupConfirmed"] = confirmed ? "true" : null,
            ["Upgrade:ReportPath"] = Path.Combine(_reports, "upgrade-report.md"),
        }, log, steps);

    private async Task CreateOldDatabaseAsync()
    {
        await using var db = Context();
        await db.GetService<IMigrator>().MigrateAsync(LastOldMigration, Token);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT dbo.HotelRooms (Name, Occupancy, RegularRate, Details, SqrFt, IsActive, IsBooked, IsDeleted, "
            + "CreatedDate, UpdatedDate, DeletedDate) VALUES (N'Old room', 2, 10, N'd', 20, 1, 0, 0, "
            + "SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME())", Token);
    }

    [Fact]
    public async Task An_absent_database_is_created_and_a_second_run_changes_nothing()
    {
        await using var services = Host();

        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));
        await using var db = Context();
        var applied = (await db.Database.GetAppliedMigrationsAsync(Token)).ToList();
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));

        Assert.Equal(applied, await db.Database.GetAppliedMigrationsAsync(Token));
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Token));
        Assert.False(File.Exists(Path.Combine(_reports, "upgrade-report.md")));
    }

    [Fact]
    public async Task A_database_with_data_needs_a_confirmed_backup()
    {
        await CreateOldDatabaseAsync();
        var log = new CapturedLog();
        await using var refused = Host(log: log);
        await using var confirmed = Host(confirmed: true);

        Assert.Equal(SetupExitCode.BackupRequired, await SetupHost.RunAsync(refused));
        await using var db = Context();
        Assert.Single(await db.Database.GetPendingMigrationsAsync(Token));
        Assert.Contains("BACKUP DATABASE", log.Text);

        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(confirmed));
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Token));
        Assert.Equal("Old room", (await db.HotelRooms.SingleAsync(Token)).Name);

        // Nothing is pending now, so no confirmation is asked again.
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(refused));
    }

    [Fact]
    public async Task A_step_runs_once_and_a_step_that_did_not_apply_is_asked_again()
    {
        var done = new Step("done", "- a line");
        var skipped = new Step("skipped", null);
        await using var services = Host(steps: [done, skipped]);

        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));

        Assert.Equal(1, done.Runs);
        Assert.Equal(2, skipped.Runs);
        await using var db = Context();
        Assert.Equal("done", (await db.UpgradeRuns.SingleAsync(Token)).Step);
        Assert.Contains("- a line", await File.ReadAllTextAsync(Path.Combine(_reports, "upgrade-report.md"), Token));
    }

    [Fact]
    public async Task A_failing_step_is_named_rolled_back_and_run_again()
    {
        var failing = new Step("failing", "", fail: true);
        var log = new CapturedLog();
        await using var services = Host(log: log, steps: [new Step("first", ""), failing]);

        Assert.Equal(SetupExitCode.Failed, await SetupHost.RunAsync(services));
        Assert.Contains("upgrade step 'failing'", log.Text);
        await using var db = Context();
        Assert.Equal("first", (await db.UpgradeRuns.SingleAsync(Token)).Step);
        Assert.Empty(await db.HotelRooms.ToListAsync(Token));

        failing.Fail = false;
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));
        Assert.Equal(2, await db.UpgradeRuns.CountAsync(Token));
        Assert.Single(await db.HotelRooms.ToListAsync(Token));
    }

    /// <summary>Adds a room, then optionally fails, to show what the transaction keeps.</summary>
    private sealed class Step(string name, string? report, bool fail = false) : IUpgradeStep
    {
        public string Name => name;
        public bool Fail { get; set; } = fail;
        public int Runs { get; private set; }

        public async Task<string?> RunAsync(CoreDbContext db, CancellationToken cancellationToken)
        {
            Runs++;
            if (name == "failing")
            {
                db.HotelRooms.Add(new HotelRoom { Name = "From step", Details = "d" });
                await db.SaveChangesAsync(cancellationToken);
            }

            if (Fail)
                throw new InvalidOperationException("step failed");

            return report;
        }
    }
}
