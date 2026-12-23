using System.Threading;
using System.Threading.Tasks;

namespace DataAccess.Setup;

/// <summary>
/// The work behind the API's <c>--setup</c> switch (architecture 3.3): wait for SQL Server, guard the backup,
/// migrate and run the upgrade steps.
/// </summary>
public interface ISetupRunner
{
    /// <returns>The process exit code, one of <see cref="SetupExitCode"/>.</returns>
    Task<int> RunAsync(CancellationToken cancellationToken);
}
