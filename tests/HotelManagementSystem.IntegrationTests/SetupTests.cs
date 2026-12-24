using DataAccess.Data;
using HotelManagementSystem.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HotelManagementSystem.IntegrationTests;

/// <summary>AC-M6-04, AC-DK-02, AC-ID-07: the real <c>--setup</c> process against a real SQL Server.</summary>
public sealed class SetupTests(SqlServerFixture server)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static CoreDbContext Context(string connectionString) =>
        new(new DbContextOptionsBuilder<CoreDbContext>().UseSqlServer(connectionString).Options);

    [Fact]
    public async Task M6_04_an_absent_database_is_created_and_a_second_run_changes_nothing()
    {
        var database = server.NewDatabase("HmsSetup");
        Assert.False(await Database.ExistsAsync(database));

        var first = await ApiProcess.SetupAsync(database);

        Assert.True(first.ExitCode == 0, first.Output);
        await using var db = Context(database);
        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync(Token));
        var schema = await Database.SchemaAsync(database);
        var tables = await Database.TablesAsync(database);
        Assert.Subset(tables.ToHashSet(),
            new HashSet<string> { "name=Users", "name=HotelRooms", "name=RoomOrderDetails", "name=UpgradeRuns",
                "name=AspNetUserLogins" });
        // ID-07: no password and no refresh token is stored, even on a new database.
        Assert.DoesNotContain(schema, line => line.Contains("column Users.PasswordHash ")
            || line.Contains("column Users.RefreshToken "));
        var rows = await RowsAsync(database, tables);

        var second = await ApiProcess.SetupAsync(database);

        Assert.True(second.ExitCode == 0, second.Output);
        Assert.Equal(schema, await Database.SchemaAsync(database));
        Assert.Equal(rows, await RowsAsync(database, tables));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    [InlineData("yes")]
    public async Task M6_04_an_old_database_is_not_touched_without_a_confirmed_backup(string? confirmation)
    {
        var database = server.NewDatabase("HmsGuard");
        await Database.LoadNet8BaselineAsync(database);
        var schema = await Database.SchemaAsync(database);
        var tables = await Database.TablesAsync(database);
        var rows = await RowsAsync(database, tables);

        var run = await ApiProcess.SetupAsync(database,
            confirmation is null ? [] : [("Upgrade:BackupConfirmed", confirmation)]);

        Assert.True(run.ExitCode == 2, $"Exit code {run.ExitCode}:\n{run.Output}");
        Assert.Contains("Nothing was changed", run.Output);
        Assert.Contains($"BACKUP DATABASE [{Database.Name(database)}]", run.Output);
        Assert.DoesNotContain(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(database).Password, run.Output);
        Assert.Equal(schema, await Database.SchemaAsync(database));
        Assert.Equal(rows, await RowsAsync(database, tables));
    }

    [Fact]
    public async Task M6_04_the_confirmed_upgrade_keeps_every_record_and_runs_again_without_changes()
    {
        var database = server.NewDatabase("HmsUpgrade");
        await Database.LoadNet8BaselineAsync(database);
        var oldSchema = await Database.SchemaAsync(database);
        // The migration history is the one table that is meant to gain a row.
        var oldTables = (await Database.TablesAsync(database))
            .Select(t => t["name=".Length..]).Where(t => t != "__EFMigrationsHistory").ToList();
        var dropped = new[] { "Users.PasswordHash", "Users.RefreshToken" };
        var oldRows = await Database.RowsAsync(database, oldTables, dropped);
        // The old passwords really were there to be dropped.
        Assert.Contains(oldSchema, line => line.Contains("column Users.PasswordHash "));
        Assert.Contains(oldSchema, line => line.Contains("column Users.RefreshToken "));
        // The sizes baseline.md records, so that an empty comparison cannot pass.
        Assert.Equal((12, 7, 16, 6), (oldRows["Users"].Count, oldRows["HotelRooms"].Count,
            oldRows["RoomOrderDetails"].Count, oldRows["HotelRoomImages"].Count));

        var upgrade = await ApiProcess.SetupAsync(database, ("Upgrade:BackupConfirmed", "true"));

        Assert.True(upgrade.ExitCode == 0, upgrade.Output);
        Assert.Equal(oldRows, await Database.RowsAsync(database, oldTables, dropped));
        // Slice 2 drops the password and refresh token columns (ID-07), slice 1 added UpgradeRuns, and nothing else
        // changes (architecture 3.2). Later slices will change this.
        var newSchema = await Database.SchemaAsync(database);
        var removed = oldSchema.Except(newSchema).Order().ToList();
        Assert.Equal(2, removed.Count);
        Assert.Contains("column Users.PasswordHash ", removed[0]);
        Assert.Contains("column Users.RefreshToken ", removed[1]);
        Assert.All(newSchema.Except(oldSchema), line => Assert.Contains("UpgradeRuns", line));
        // DM-5: the identity step ran once and listed the accounts that held a staff role.
        var runs = await Database.RowsAsync(database, ["UpgradeRuns"]);
        var run = Assert.Single(runs["UpgradeRuns"]);
        Assert.Contains("Step=identity", run);
        Assert.Contains("admin@example.test: Admin", run);
        Assert.Contains("dev@example.test: Developer", run);
        await using var db = Context(database);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Token));
        // The current model can read the old data.
        Assert.Equal(12, await db.Users.CountAsync(Token));
        Assert.Equal(7, (await db.HotelRooms.Include(r => r.HotelRoomImages).ToListAsync(Token)).Count);
        Assert.Equal(16, (await db.RoomOrderDetails.ToListAsync(Token)).Count);

        var again = await ApiProcess.SetupAsync(database);

        Assert.True(again.ExitCode == 0, again.Output);
        Assert.Equal(newSchema, await Database.SchemaAsync(database));
        Assert.Equal(oldRows, await Database.RowsAsync(database, oldTables, dropped));
        Assert.Equal(runs, await Database.RowsAsync(database, ["UpgradeRuns"]));
    }

    [Fact]
    public async Task M6_04_a_failed_upgrade_names_the_failing_stage_and_keeps_the_data()
    {
        var database = server.NewDatabase("HmsFailed");
        await Database.LoadNet8BaselineAsync(database);
        // Makes the pending migration fail inside the engine.
        await Database.ExecuteAsync(database, "CREATE TABLE dbo.UpgradeRuns (Blocker int)");
        var tables = await Database.TablesAsync(database);
        var rows = await RowsAsync(database, tables);

        var run = await ApiProcess.SetupAsync(database, ("Upgrade:BackupConfirmed", "true"));

        Assert.True(run.ExitCode == 1, $"Exit code {run.ExitCode}:\n{run.Output}");
        Assert.Contains("Database setup failed at migrate", run.Output);
        Assert.Contains("Net11Baseline", run.Output);
        Assert.Contains("restore the backup", run.Output);
        Assert.Equal(rows, await RowsAsync(database, tables));
    }

    private static Task<Dictionary<string, List<string>>> RowsAsync(string database, List<string> tables) =>
        Database.RowsAsync(database, tables.Select(t => t["name=".Length..]));
}
