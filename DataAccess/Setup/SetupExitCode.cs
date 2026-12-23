namespace DataAccess.Setup;

/// <summary>Exit codes of <c>--setup</c>.</summary>
public static class SetupExitCode
{
    public const int Success = 0;

    /// <summary>Setup failed; the log names the step.</summary>
    public const int Failed = 1;

    /// <summary>The database holds data, migrations are pending and no backup was confirmed. Nothing changed.</summary>
    public const int BackupRequired = 2;
}
