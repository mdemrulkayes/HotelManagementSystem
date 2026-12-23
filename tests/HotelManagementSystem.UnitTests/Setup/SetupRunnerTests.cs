using DataAccess.Data;
using DataAccess.Setup;

namespace HotelManagementSystem.UnitTests.Setup;

public sealed class SetupRunnerTests
{
    [Fact]
    public async Task A_missing_connection_string_is_named()
    {
        var log = new CapturedLog();
        await using var services = SetupHost.Create("", log: log);

        Assert.Equal(SetupExitCode.Failed, await SetupHost.RunAsync(services));
        Assert.Contains("ConnectionStrings:DBCS", log.Text);
    }

    [Fact]
    public async Task An_unreachable_server_fails_at_the_waiting_stage_without_printing_the_password()
    {
        var log = new CapturedLog();
        await using var services = SetupHost.Create(
            "Server=tcp:127.0.0.1,1;Database=HmsDbNone;User Id=sa;Password=not-to-be-printed;TrustServerCertificate=True",
            new() { ["Upgrade:WaitSeconds"] = "0" }, log);

        Assert.Equal(SetupExitCode.Failed, await SetupHost.RunAsync(services));
        Assert.Contains("wait for SQL Server", log.Text);
        Assert.DoesNotContain("not-to-be-printed", log.Text);
    }

    [Fact]
    public void The_report_has_a_section_for_each_step()
    {
        var text = UpgradeReportText(
            new UpgradeRun { Step = "identity", CompletedUtc = new DateTime(2026, 1, 2, 3, 4, 0), Report = "- one\n" },
            new UpgradeRun { Step = "catalogue", CompletedUtc = new DateTime(2026, 1, 2, 3, 5, 0) });

        Assert.Equal(
            "# Upgrade report\n\n## identity (2026-01-02 03:04 UTC)\n\n- one\n"
            + "\n## catalogue (2026-01-02 03:05 UTC)\n\nNothing to report.\n", text);
    }

    [Fact]
    public void The_backup_command_names_the_database_and_a_new_file_each_time()
    {
        var first = Command("Hotel]Db", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

        Assert.Contains("BACKUP DATABASE [Hotel]]Db] TO DISK = N'Hotel_Db_20260102-030405.bak'", first);
        Assert.DoesNotContain(" -P ", first);
    }

    // The report and guard types are internal to DataAccess.
    private static string UpgradeReportText(params UpgradeRun[] runs) =>
        (string)Internal("UpgradeReport").GetMethod("Render")!.Invoke(null, [runs])!;

    private static string Command(string database, DateTimeOffset now) =>
        (string)Internal("BackupGuard").GetMethod("BackupCommand")!.Invoke(null, [database, now])!;

    private static Type Internal(string name) =>
        typeof(ISetupRunner).Assembly.GetType($"DataAccess.Setup.{name}", throwOnError: true)!;
}
