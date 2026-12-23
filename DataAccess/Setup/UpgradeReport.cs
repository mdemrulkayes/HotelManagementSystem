using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DataAccess.Setup;

/// <summary>The combined report of all completed steps. It can hold email addresses: never log its content.</summary>
internal static class UpgradeReport
{
    public static string Render(IEnumerable<UpgradeRun> runs)
    {
        var text = new StringBuilder("# Upgrade report\n");
        foreach (var run in runs)
        {
            text.Append("\n## ").Append(run.Step).Append(" (")
                .Append(run.CompletedUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture))
                .Append(")\n\n")
                .Append(string.IsNullOrWhiteSpace(run.Report) ? "Nothing to report." : run.Report.TrimEnd())
                .Append('\n');
        }

        return text.ToString();
    }

    /// <summary>
    /// Writes the report from <c>UpgradeRuns</c>, so a run after a failed write restores it. No file without a
    /// completed step.
    /// </summary>
    public static async Task WriteAsync(CoreDbContext db, string path, ILogger logger,
        CancellationToken cancellationToken)
    {
        var runs = await db.UpgradeRuns.AsNoTracking()
            .OrderBy(run => run.CompletedUtc).ThenBy(run => run.Step)
            .ToListAsync(cancellationToken);
        if (runs.Count == 0)
            return;

        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllTextAsync(fullPath, Render(runs), cancellationToken);
        logger.LogInformation("Upgrade report written to {Path}", fullPath);
    }
}
