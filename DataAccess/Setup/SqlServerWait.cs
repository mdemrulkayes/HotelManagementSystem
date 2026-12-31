using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace DataAccess.Setup;

internal static class SqlServerWait
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);
    private const int Online = 0;

    /// <summary>
    /// Waits until the server answers and the database is either absent or online. It asks <c>master</c>, so an
    /// absent database is not mistaken for a server that is down.
    /// </summary>
    /// <returns>Whether the database exists.</returns>
    public static async Task<bool> UntilReadyAsync(string connectionString, TimeSpan wait, TimeProvider time,
        ILogger logger, CancellationToken cancellationToken)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        var database = builder.InitialCatalog;
        builder.InitialCatalog = "master";
        builder.ConnectTimeout = 5;
        builder.Pooling = false;

        var started = time.GetTimestamp();
        var announced = false;
        while (true)
        {
            Exception? failure = null;
            try
            {
                await using var connection = new SqlConnection(builder.ConnectionString);
                await connection.OpenAsync(cancellationToken);
                await using var command = connection.CreateCommand();
                command.CommandText = "SELECT CAST([state] AS int) FROM sys.databases WHERE [name] = @name";
                command.Parameters.AddWithValue("@name", database);

                var state = await command.ExecuteScalarAsync(cancellationToken);
                if (state is null)
                    return false;
                if ((int)state == Online)
                    return true;
            }
            catch (SqlException exception) when (!cancellationToken.IsCancellationRequested)
            {
                failure = exception;
            }

            if (time.GetElapsedTime(started) >= wait)
                throw new TimeoutException(
                    $"SQL Server was not ready within {wait.TotalSeconds:0} seconds.", failure);

            if (!announced)
            {
                logger.LogInformation("Waiting up to {Seconds} seconds for SQL Server", wait.TotalSeconds);
                announced = true;
            }

            await Task.Delay(RetryDelay, time, cancellationToken);
        }
    }
}
