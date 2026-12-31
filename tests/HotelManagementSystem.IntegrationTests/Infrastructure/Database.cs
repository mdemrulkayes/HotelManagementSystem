using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace HotelManagementSystem.IntegrationTests.Infrastructure;

/// <summary>Plain SQL, so that what a test reads does not depend on the model under test.</summary>
internal static partial class Database
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static string Name(string connectionString) =>
        new SqlConnectionStringBuilder(connectionString).InitialCatalog;

    private static string Master(string connectionString) =>
        new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" }.ConnectionString;

    private static async Task<SqlConnection> OpenAsync(string connectionString)
    {
        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Token);
        return connection;
    }

    public static async Task ExecuteAsync(string connectionString, string sql, params (string, object)[] parameters)
    {
        await using var connection = await OpenAsync(connectionString);
        await using var command = new SqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        await command.ExecuteNonQueryAsync(Token);
    }

    public static async Task<T> ScalarAsync<T>(string connectionString, string sql,
        params (string, object)[] parameters)
    {
        await using var connection = await OpenAsync(connectionString);
        await using var command = new SqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return (T)(await command.ExecuteScalarAsync(Token))!;
    }

    public static async Task<bool> ExistsAsync(string connectionString) =>
        await ScalarAsync<int>(Master(connectionString), "SELECT COUNT(*) FROM sys.databases WHERE name = @n",
            ("@n", Name(connectionString))) == 1;

    /// <summary>An account as the old application left it: no login row, so no provider has claimed it yet.</summary>
    public static async Task<string> AddLegacyAccountAsync(string connectionString, string email, bool confirmed,
        string name = "Legacy Person", bool deleted = false)
    {
        var id = Guid.NewGuid().ToString();
        await ExecuteAsync(connectionString, """
            INSERT INTO Users (Id, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, SecurityStamp,
                ConcurrencyStamp, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount, Name,
                IsDeleted, UserType)
            VALUES (@id, @email, UPPER(@email), @email, UPPER(@email), @confirmed, 'stamp', 'concurrency', 0, 0, 1, 0,
                @name, @deleted, 1)
            """, ("@id", id), ("@email", email), ("@confirmed", confirmed), ("@name", name), ("@deleted", deleted));
        return id;
    }

    /// <summary>The account id each login of a provider points to, by subject.</summary>
    public static async Task<Dictionary<string, string>> LoginsAsync(string connectionString, string providerKey)
    {
        var rows = await RowsAsync(connectionString, ["AspNetUserLogins"]);
        return rows["AspNetUserLogins"]
            .Select(line => line.Split('|').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => p[1]))
            .Where(row => row["LoginProvider"] == providerKey)
            .ToDictionary(row => row["ProviderKey"], row => row["UserId"]);
    }
    public static Task SetOnlineAsync(string connectionString, bool online) =>
        ExecuteAsync(Master(connectionString),
            $"ALTER DATABASE [{Name(connectionString)}] SET {(online ? "ONLINE" : "OFFLINE WITH ROLLBACK IMMEDIATE")}");

    /// <summary>A database as the old .NET 8 app left it, from <c>Fixtures/net8-baseline.sql</c>.</summary>
    public static async Task LoadNet8BaselineAsync(string connectionString)
    {
        await ExecuteAsync(Master(connectionString), $"CREATE DATABASE [{Name(connectionString)}]");
        var script = await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "net8-baseline.sql"), Token);

        // One connection for all batches: the script holds SET options and a transaction across GO.
        await using var connection = await OpenAsync(connectionString);
        foreach (var batch in BatchSeparator().Split(script).Where(b => !string.IsNullOrWhiteSpace(b)))
        {
            await using var command = new SqlCommand(batch, connection);
            await command.ExecuteNonQueryAsync(Token);
        }
    }

    /// <summary>Every column, index and foreign key, one line each.</summary>
    public static Task<List<string>> SchemaAsync(string connectionString) => LinesAsync(connectionString, """
        SELECT CONCAT('column ', t.name, '.', c.name, ' ', y.name, ' ', c.max_length, ' ', c.precision, ' ',
                      c.scale, ' null=', c.is_nullable) COLLATE DATABASE_DEFAULT
        FROM sys.tables t JOIN sys.columns c ON c.object_id = t.object_id
        JOIN sys.types y ON y.user_type_id = c.user_type_id
        UNION ALL
        SELECT CONCAT('index ', t.name, '.', i.name, ' unique=', i.is_unique) COLLATE DATABASE_DEFAULT
        FROM sys.tables t JOIN sys.indexes i ON i.object_id = t.object_id WHERE i.name IS NOT NULL
        UNION ALL
        SELECT CONCAT('fk ', OBJECT_NAME(parent_object_id), '.', name, ' -> ', OBJECT_NAME(referenced_object_id),
                      ' on delete ', delete_referential_action_desc) COLLATE DATABASE_DEFAULT
        FROM sys.foreign_keys
        """);

    public static Task<List<string>> TablesAsync(string connectionString) =>
        LinesAsync(connectionString, "SELECT name FROM sys.tables");

    /// <summary>Every value of every row of the given tables, as sorted text.</summary>
    public static async Task<Dictionary<string, List<string>>> RowsAsync(string connectionString,
        IEnumerable<string> tables, params string[] ignoredColumns)
    {
        var rows = new Dictionary<string, List<string>>();
        foreach (var table in tables)
            rows[table] = await LinesAsync(connectionString, $"SELECT * FROM [{table}]",
                column => !ignoredColumns.Contains($"{table}.{column}"));
        return rows;
    }

    /// <summary>The rows of a query as sorted text.</summary>
    public static async Task<List<string>> LinesAsync(string connectionString, string sql,
        Func<string, bool>? keepColumn = null)
    {
        await using var connection = await OpenAsync(connectionString);
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var lines = new List<string>();
        var values = new object[reader.FieldCount];
        while (await reader.ReadAsync(Token))
        {
            reader.GetValues(values);
            lines.Add(string.Join('|', values.Select((v, i) => (Name: reader.GetName(i), Value: v))
                .Where(c => keepColumn?.Invoke(c.Name) ?? true).Select(c => $"{c.Name}={Text(c.Value)}")));
        }

        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    private static string Text(object value) => value switch
    {
        DBNull => "<null>",
        DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset date => date.ToString("O", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
    };

    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex BatchSeparator();
}
