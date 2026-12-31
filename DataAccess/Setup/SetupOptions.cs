using System;
using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace DataAccess.Setup;

/// <summary>The <c>Upgrade</c> settings of setup.</summary>
internal sealed record SetupOptions(bool BackupConfirmed, string ReportPath, TimeSpan ServerWait)
{
    public const string BackupConfirmedKey = "Upgrade:BackupConfirmed";
    public const string ReportPathKey = "Upgrade:ReportPath";
    public const string WaitSecondsKey = "Upgrade:WaitSeconds";

    public const string DefaultReportPath = "/data/reports/upgrade-report.md";
    private const int DefaultWaitSeconds = 90;

    public static SetupOptions From(IConfiguration configuration)
    {
        var reportPath = configuration[ReportPathKey];
        var seconds = int.TryParse(configuration[WaitSecondsKey], NumberStyles.None, CultureInfo.InvariantCulture,
            out var configured)
            ? configured
            : DefaultWaitSeconds;

        return new SetupOptions(
            bool.TryParse(configuration[BackupConfirmedKey], out var confirmed) && confirmed,
            string.IsNullOrWhiteSpace(reportPath) ? DefaultReportPath : reportPath,
            TimeSpan.FromSeconds(seconds));
    }
}
