using System.Threading;
using System.Threading.Tasks;
using DataAccess.Data;

namespace DataAccess.Setup;

/// <summary>
/// One data step of the upgrade, run after the migrations. Register it in
/// <see cref="SetupServiceCollectionExtensions.AddDatabaseSetup"/>; steps run in registration order.
/// A completed step never runs again, so a later addition needs a new <see cref="Name"/>.
/// </summary>
public interface IUpgradeStep
{
    /// <summary>The key in <c>UpgradeRuns</c>. At most <see cref="UpgradeRun.StepMaxLength"/> characters.</summary>
    string Name { get; }

    /// <summary>
    /// Runs inside a transaction that also records the step. Use <paramref name="db"/> for all changes, and do not
    /// begin or commit a transaction.
    /// </summary>
    /// <returns>
    /// The step's part of the upgrade report, empty if it has nothing to report. <c>null</c> if the step did not
    /// apply: it is then not recorded and is asked again on the next run.
    /// </returns>
    Task<string?> RunAsync(CoreDbContext db, CancellationToken cancellationToken);
}
