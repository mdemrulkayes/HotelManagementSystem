using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DataAccess.Data;
using DataAccess.Setup;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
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
        Assert.Equal(["bookings", "catalogue", "identity"], await StepsAsync(db));
        Assert.Contains("No account held the old Admin or Developer role.", await ReportAsync());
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
        Assert.Equal(4, (await db.Database.GetPendingMigrationsAsync(Token)).Count());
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
        Assert.Equal(["bookings", "catalogue", "done", "identity"], await StepsAsync(db));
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
        Assert.Equal(["bookings", "catalogue", "first", "identity"], await StepsAsync(db));
        Assert.Empty(await db.Amenities.ToListAsync(Token));

        failing.Fail = false;
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));
        Assert.Equal(["bookings", "catalogue", "failing", "first", "identity"], await StepsAsync(db));
        Assert.Single(await db.Amenities.ToListAsync(Token));
    }

    [Fact]
    public async Task The_upgrade_of_the_old_app_database_keeps_every_record_and_runs_again_without_changes()
    {
        await LoadBaselineAsync();
        var before = await SnapshotAsync();
        await using var services = Host(confirmed: true);

        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));

        var upgraded = await SnapshotAsync();
        foreach (var table in before.Keys.Where(table => table is not ("__EFMigrationsHistory" or "RoomOrderDetails")))
        {
            // Every row and value stays; only the two secrets are gone, and the catalogue columns are new.
            var expected = before[table].Select(row => row
                .Where(value => table != "Users" || value.Key is not ("PasswordHash" or "RefreshToken"))
                .Where(value => !(table == "HotelRooms" && value.Key == "IsBooked"))
                .Select(value => table == "HotelRoomImages" && value.Key == "RoomImageUrl"
                    ? new KeyValuePair<string, object>("LegacyUrl", value.Value)
                    : value)
                .OrderBy(value => value.Key, StringComparer.Ordinal));
            var actual = upgraded[table].Select(row => row
                .Where(value => !(table == "HotelRooms" && value.Key is "HotelId" or "RoomTypeId" or "NormalizedName" or "RowVersion")
                    && !(table == "HotelRoomImages" && value.Key is "FileName" or "SortOrder")));
            Assert.Equal(expected, actual);
        }

        Assert.Equal((12, 7, 16, 6), (upgraded["Users"].Count, upgraded["HotelRooms"].Count,
            upgraded["Bookings"].Count, upgraded["HotelRoomImages"].Count));
        Assert.DoesNotContain("RoomOrderDetails", upgraded.Keys);

        // The old orders keep every value under the new names, and each is settled.
        var accounts = before["Users"].Select(user => (string)user["Id"]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        object? Null(object value) => value is DBNull ? null : value;
        Assert.Equal(
            before["RoomOrderDetails"].Select(o => (o["Id"], accounts.Contains((string)o["UserId"]) ? o["UserId"] : null,
                accounts.Contains((string)o["UserId"]) ? null : o["UserId"], o["RoomId"], o["StripeSessionId"],
                o["CheckInDate"], o["CheckOutDate"], Convert.ToDecimal(o["TotalCost"]), o["IsPaymentSuccessful"],
                o["Name"], o["Email"])),
            upgraded["Bookings"].Select(b => (b["Id"], Null(b["UserId"]), Null(b["LegacyUserId"]), b["RoomId"],
                b["StripeSessionId"], b["CheckIn"], b["CheckOut"], (decimal)b["Total"], b["LegacyIsPaid"],
                b["GuestName"], b["GuestEmail"])));
        Assert.All(upgraded["Bookings"], b =>
        {
            Assert.Equal(((decimal)b["Total"], 0m, 0m, 2), ((decimal)b["Subtotal"], (decimal)b["Tax"],
                (decimal)b["TaxPercent"], (int)b["CancellationWindowDays"]));
            Assert.NotEqual((byte)0, (byte)b["Status"]);
            Assert.IsNotType<DBNull>(b["PaymentSettledUtc"]);
            Assert.IsType<DBNull>(b["PaymentReceivedUtc"]);
        });
        Assert.DoesNotContain("PasswordHash", upgraded["Users"][0].Keys);
        Assert.DoesNotContain("RefreshToken", upgraded["Users"][0].Keys);
        await using var db = Context();
        Assert.Equal(12, await db.Users.CountAsync(Token));

        var report = await ReportAsync();
        Assert.Contains("- admin@example.test: Admin\n", report);
        Assert.Contains("- dev@example.test: Developer\n", report);
        Assert.Contains("- selfmade@example.test: Admin (email not confirmed)\n", report);
        var identity = report.Split("\n## ").Single(section => section.StartsWith("identity", StringComparison.Ordinal));
        Assert.Equal(3, Regex.Count(identity, "^- ", RegexOptions.Multiline));

        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));
        Assert.Equal(upgraded, await SnapshotAsync());
    }

    [Fact]
    public async Task A_stop_inside_the_identity_migration_keeps_both_columns_and_a_rerun_finishes()
    {
        await LoadBaselineAsync();
        // The second drop of the migration fails on this index, after the first one succeeded.
        await ExecuteAsync("CREATE INDEX IX_Blocker ON dbo.Users (Id) INCLUDE (RefreshToken)");
        var users = (await SnapshotAsync())["Users"];
        var log = new CapturedLog();
        await using var services = Host(confirmed: true, log: log);

        Assert.Equal(SetupExitCode.Failed, await SetupHost.RunAsync(services));
        Assert.Contains("ProviderIdentity", log.Text);
        Assert.Equal(users, (await SnapshotAsync())["Users"]);

        await ExecuteAsync("DROP INDEX IX_Blocker ON dbo.Users");
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));
        await using var db = Context();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Token));
        Assert.Equal(["bookings", "catalogue", "identity"], await StepsAsync(db));
    }

    [Fact]
    public async Task A_stop_between_the_migration_and_the_identity_step_is_finished_by_a_rerun()
    {
        await LoadBaselineAsync();
        await using var db = Context();
        await db.Database.MigrateAsync(Token);
        // The step reads and reports, then cannot be recorded.
        await ExecuteAsync("CREATE TRIGGER dbo.Blocker ON dbo.UpgradeRuns AFTER INSERT AS THROW 50001, N'stop', 1;");
        var log = new CapturedLog();
        await using var services = Host(log: log);

        Assert.Equal(SetupExitCode.Failed, await SetupHost.RunAsync(services));
        Assert.Contains("upgrade step 'identity'", log.Text);
        Assert.Empty(await StepsAsync(db));
        Assert.False(File.Exists(ReportFile));

        await ExecuteAsync("DROP TRIGGER dbo.Blocker");
        // Nothing is pending any more, so no backup confirmation is asked.
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));
        Assert.Equal(["bookings", "catalogue", "identity"], await StepsAsync(db));
        Assert.Contains("admin@example.test", await ReportAsync());
        Assert.DoesNotContain("admin@example.test", log.Text);
    }

    private string ReportFile => Path.Combine(_reports, "upgrade-report.md");

    private Task<string> ReportAsync() => File.ReadAllTextAsync(ReportFile, Token);

    private static async Task<List<string>> StepsAsync(CoreDbContext db) =>
        await db.UpgradeRuns.Select(run => run.Step).OrderBy(step => step).ToListAsync(Token);

    /// <summary>The database the .NET 8 app left, from the integration tests' script.</summary>
    private async Task LoadBaselineAsync([CallerFilePath] string source = "")
    {
        var script = await File.ReadAllTextAsync(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!,
            "..", "..", "HotelManagementSystem.IntegrationTests", "Fixtures", "net8-baseline.sql")), Token);
        await using (var db = Context())
            await db.GetService<IRelationalDatabaseCreator>().CreateAsync(Token);

        // One connection for all batches: the script holds SET options and a transaction across GO.
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync(Token);
        foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline)
                     .Where(batch => !string.IsNullOrWhiteSpace(batch)))
        {
            await using var command = new SqlCommand(batch, connection);
            await command.ExecuteNonQueryAsync(Token);
        }
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var db = Context();
        await db.Database.ExecuteSqlRawAsync(sql, Token);
    }

    /// <summary>Every column of every row of every table, in a stable order.</summary>
    private async Task<Dictionary<string, List<SortedDictionary<string, object>>>> SnapshotAsync()
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync(Token);
        var tables = new List<string>();
        await using (var command = new SqlCommand("SELECT name FROM sys.tables", connection))
        await using (var reader = await command.ExecuteReaderAsync(Token))
        {
            while (await reader.ReadAsync(Token))
                tables.Add(reader.GetString(0));
        }

        var snapshot = new Dictionary<string, List<SortedDictionary<string, object>>>();
        foreach (var table in tables)
        {
            var rows = new List<SortedDictionary<string, object>>();
            // The first columns of each table identify its rows.
            await using var command = new SqlCommand($"SELECT * FROM [{table}] ORDER BY 1, 2", connection);
            await using var reader = await command.ExecuteReaderAsync(Token);
            while (await reader.ReadAsync(Token))
            {
                var row = new SortedDictionary<string, object>(StringComparer.Ordinal);
                for (var i = 0; i < reader.FieldCount; i++)
                    row[reader.GetName(i)] = reader.GetValue(i);
                rows.Add(row);
            }

            snapshot[table] = rows;
        }

        return snapshot;
    }

    /// <summary>Adds an amenity, then optionally fails, to show what the transaction keeps.</summary>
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
                db.Amenities.Add(new Amenity { Name = "From step", NormalizedName = "FROM STEP" });
                await db.SaveChangesAsync(cancellationToken);
            }

            if (Fail)
                throw new InvalidOperationException("step failed");

            return report;
        }
    }
}
