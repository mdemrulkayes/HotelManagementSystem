using DataAccess.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>
/// A throwaway <c>HmsApi*</c> database on a real SQL Server, only when <c>HMS_TEST_SQL</c> holds a server connection
/// string (no database).
/// </summary>
internal sealed class SqlDatabase : IAsyncDisposable
{
    private SqlDatabase(string connectionString) => ConnectionString = connectionString;

    public string ConnectionString { get; }

    public static async Task<SqlDatabase> CreateAsync()
    {
        var server = Environment.GetEnvironmentVariable("HMS_TEST_SQL");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(server), "HMS_TEST_SQL is not set.");

        var database = new SqlDatabase(new SqlConnectionStringBuilder(server)
        {
            InitialCatalog = $"HmsApiTest_{Guid.NewGuid():N}",
        }.ConnectionString);
        await using var db = database.Context();
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        return database;
    }

    public CoreDbContext Context(params IInterceptor[] interceptors) => new(Options(interceptors));

    public IDbContextFactory<CoreDbContext> Factory(params IInterceptor[] interceptors) =>
        new ContextFactory(Options(interceptors));

    private DbContextOptions<CoreDbContext> Options(IInterceptor[] interceptors) =>
        new DbContextOptionsBuilder<CoreDbContext>().UseSqlServer(ConnectionString)
            .AddInterceptors(interceptors).Options;

    public async ValueTask DisposeAsync()
    {
        await using var db = Context();
        SqlConnection.ClearPool(new SqlConnection(ConnectionString));
        await db.Database.EnsureDeletedAsync();
    }

    private sealed class ContextFactory(DbContextOptions<CoreDbContext> options) : IDbContextFactory<CoreDbContext>
    {
        public CoreDbContext CreateDbContext() => new(options);
    }
}
