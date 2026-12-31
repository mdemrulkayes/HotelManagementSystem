namespace HotelManagementSystem.IntegrationTests.Infrastructure;

/// <summary>A database the real <c>--setup</c> created from nothing, with the API on it. One per test class.</summary>
public sealed class FreshApi(SqlServerFixture server) : IAsyncLifetime
{
    public string ConnectionString { get; } = server.NewDatabase("HmsFresh");

    internal ApiFactory Api { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var setup = await ApiProcess.SetupAsync(ConnectionString);
        Assert.True(setup.ExitCode == 0, setup.Output);
        Api = new ApiFactory(ConnectionString);
    }

    public ValueTask DisposeAsync() => Api?.DisposeAsync() ?? ValueTask.CompletedTask;
}

/// <summary>
/// The .NET 8 baseline database upgraded by the real <c>--setup</c> with the backup confirmed, with the API on it.
/// Accounts and rooms are the fake ones of the fixture script. They have no sign-in of their own: the tests give them one.
/// </summary>
public sealed class UpgradedApi(SqlServerFixture server) : IAsyncLifetime
{
    public const string Guest = "guest@example.test";

    public string ConnectionString { get; } = server.NewDatabase("HmsUpgraded");

    internal ApiFactory Api { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await Database.LoadNet8BaselineAsync(ConnectionString);
        var setup = await ApiProcess.SetupAsync(ConnectionString, ("Upgrade:BackupConfirmed", "true"));
        Assert.True(setup.ExitCode == 0, setup.Output);
        Api = new ApiFactory(ConnectionString);
    }

    public ValueTask DisposeAsync() => Api?.DisposeAsync() ?? ValueTask.CompletedTask;
}
