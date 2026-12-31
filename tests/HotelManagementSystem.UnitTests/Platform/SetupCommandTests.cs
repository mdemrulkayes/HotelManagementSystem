using DataAccess.Setup;
using HotelManagementSystem.Api.Infrastructure.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace HotelManagementSystem.UnitTests.Platform;

public sealed class SetupCommandTests
{
    private static async Task<int> RunAsync(Func<CancellationToken, Task<int>> run, CancellationToken token)
    {
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddScoped<ISetupRunner>(_ => new Runner(run))
            .BuildServiceProvider();
        return await SetupCommand.ExecuteAsync(services, token);
    }

    [Fact]
    public async Task Returns_the_exit_code_of_the_runner() =>
        Assert.Equal(0, await RunAsync(_ => Task.FromResult(0), TestContext.Current.CancellationToken));

    [Fact]
    public async Task A_failing_runner_gives_a_failure_code() =>
        Assert.Equal(1, await RunAsync(_ => throw new InvalidOperationException("step"),
            TestContext.Current.CancellationToken));

    [Fact]
    public async Task A_cancelled_run_gives_a_failure_code()
    {
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        Assert.Equal(1, await RunAsync(token => Task.FromCanceled<int>(token), cancel.Token));
    }

    private sealed class Runner(Func<CancellationToken, Task<int>> run) : ISetupRunner
    {
        public Task<int> RunAsync(CancellationToken cancellationToken) => run(cancellationToken);
    }
}
