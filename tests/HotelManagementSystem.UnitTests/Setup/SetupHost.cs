using System.Collections.Concurrent;
using DataAccess.Data;
using DataAccess.Setup;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.UnitTests.Setup;

/// <summary>The services <c>--setup</c> builds, without the web host.</summary>
internal static class SetupHost
{
    public static ServiceProvider Create(string connectionString, Dictionary<string, string?>? settings = null,
        CapturedLog? log = null, params IUpgradeStep[] steps) =>
        Create(connectionString, settings, TimeProvider.System, log, steps);

    /// <summary>The same, with a clock of the test's choosing (the bookings step reads each hotel's today).</summary>
    public static ServiceProvider Create(string connectionString, Dictionary<string, string?>? settings,
        TimeProvider time, CapturedLog? log = null, params IUpgradeStep[] steps)
    {
        var values = settings ?? [];
        values["ConnectionStrings:DBCS"] = connectionString;

        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(values).Build())
            .AddSingleton(time)
            .AddLogging(logging =>
            {
                if (log is not null)
                    logging.AddProvider(log);
            });
        services.AddDbContextFactory<CoreDbContext>(o => o.UseSqlServer(connectionString), ServiceLifetime.Scoped);
        services.AddDatabaseSetup();
        foreach (var step in steps)
            services.AddSingleton(step);

        return services.BuildServiceProvider();
    }

    public static async Task<int> RunAsync(ServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISetupRunner>()
            .RunAsync(TestContext.Current.CancellationToken);
    }
}

internal sealed class CapturedLog : ILoggerProvider, ILogger
{
    public ConcurrentQueue<string> Messages { get; } = new();

    public string Text => string.Join('\n', Messages);

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) => Messages.Enqueue(formatter(state, exception));

    public void Dispose()
    {
    }
}

/// <summary>A clock that stands still.</summary>
internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
