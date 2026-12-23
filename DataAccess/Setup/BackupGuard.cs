using System;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace DataAccess.Setup;

/// <summary>DM-6: a database with data is not upgraded before the operator confirms a backup.</summary>
internal static class BackupGuard
{
    /// <summary>
    /// Whether the existing database holds users or rooms. Plain SQL, because the schema may be older than the
    /// model, and a table may not exist at all.
    /// </summary>
    public static async Task<bool> HoldsDataAsync(CoreDbContext db, CancellationToken cancellationToken)
    {
        const string sql = """
            DECLARE @found bit = 0;
            IF OBJECT_ID(N'dbo.Users', N'U') IS NOT NULL
                EXEC sp_executesql N'IF EXISTS (SELECT 1 FROM dbo.Users) SET @f = 1', N'@f bit OUTPUT', @found OUTPUT;
            IF @found = 0 AND OBJECT_ID(N'dbo.HotelRooms', N'U') IS NOT NULL
                EXEC sp_executesql N'IF EXISTS (SELECT 1 FROM dbo.HotelRooms) SET @f = 1', N'@f bit OUTPUT', @found OUTPUT;
            SELECT @found;
            """;

        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
            command.CommandType = CommandType.Text;
            return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// The documented backup command. It holds no password: sqlcmd asks for it. The file name carries the time, so
    /// that running it again after a failed upgrade does not overwrite the good backup.
    /// </summary>
    public static string BackupCommand(string database, DateTimeOffset now)
    {
        var safe = new string(database.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_')
            .ToArray());
        var file = $"{safe}_{now.UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.bak";
        var name = database.Replace("]", "]]", StringComparison.Ordinal);

        return "docker exec -it local-sql-server-db /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -Q "
            + $"\"BACKUP DATABASE [{name}] TO DISK = N'{file}' WITH COPY_ONLY, CHECKSUM\"";
    }
}
