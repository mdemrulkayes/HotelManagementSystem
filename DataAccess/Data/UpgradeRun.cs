using System;

namespace DataAccess.Data;

/// <summary>One completed upgrade step of the database setup. A recorded step never runs again.</summary>
public class UpgradeRun
{
    public const int StepMaxLength = 100;

    public string Step { get; set; } = null!;
    public DateTime CompletedUtc { get; set; }

    /// <summary>The step's part of the upgrade report. It can contain email addresses, so it is never logged.</summary>
    public string Report { get; set; } = "";
}
