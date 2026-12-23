using HotelManagementSystem.IntegrationTests.Infrastructure;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

[assembly: AssemblyFixture(typeof(SqlServerFixture))]

namespace HotelManagementSystem.IntegrationTests.Infrastructure;

/// <summary>
/// One throwaway SQL Server 2025 container for the whole run. Tests share the server, never a database: each test
/// class (or test that changes schema) asks for its own name. The container is removed with the run.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    private readonly MsSqlContainer _container =
        new MsSqlBuilder("mcr.microsoft.com/mssql/server:2025-latest").Build();

    public ValueTask InitializeAsync() => new(_container.StartAsync());

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    /// <summary>A connection string for a database that does not exist yet.</summary>
    public string NewDatabase(string prefix) =>
        new SqlConnectionStringBuilder(_container.GetConnectionString())
        {
            InitialCatalog = $"{prefix}_{Guid.NewGuid():N}",
        }.ConnectionString;
}
