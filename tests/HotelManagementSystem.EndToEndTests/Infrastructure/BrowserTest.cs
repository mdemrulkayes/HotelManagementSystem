using HotelManagementSystem.EndToEndTests.Infrastructure;
using Microsoft.Playwright;

[assembly: AssemblyFixture(typeof(BrowserFixture))]

namespace HotelManagementSystem.EndToEndTests.Infrastructure;

/// <summary>One headless Chromium for the run, started only when a test needs it.</summary>
public sealed class BrowserFixture : IAsyncDisposable
{
    private readonly SemaphoreSlim _starting = new(1, 1);
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public async Task<IBrowser> BrowserAsync()
    {
        await _starting.WaitAsync();
        try
        {
            _playwright ??= await Playwright.CreateAsync();
            return _browser ??= await _playwright.Chromium.LaunchAsync();
        }
        finally
        {
            _starting.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_browser is not null)
            await _browser.DisposeAsync();
        _playwright?.Dispose();
        _starting.Dispose();
    }
}

/// <summary>A browser context of its own per test. A failed test leaves a trace in <c>TestResults</c>.</summary>
public abstract class BrowserTest(BrowserFixture browser) : IAsyncLifetime
{
    private IBrowserContext? _context;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    protected Task<IPage> GuestPageAsync() => PageAsync(E2ESettings.GuestUrl, "guest", "HMS_E2E_GUEST_URL");

    protected Task<IPage> AdminPageAsync() => PageAsync(E2ESettings.AdminUrl, "admin", "HMS_E2E_ADMIN_URL");

    private async Task<IPage> PageAsync(string? address, string site, string variable)
    {
        Assert.SkipWhen(address is null,
            $"No {site} site address: set HMS_E2E=true for the compose stack, or {variable}.");

        _context = await (await browser.BrowserAsync()).NewContextAsync(new() { BaseURL = address });
        // The first load downloads the WebAssembly runtime.
        _context.SetDefaultTimeout(30_000);
        Assertions.SetDefaultExpectTimeout(30_000);
        await _context.Tracing.StartAsync(new() { Screenshots = true, Snapshots = true });
        return await _context.NewPageAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_context is null)
            return;

        var test = TestContext.Current;
        var failed = test.TestState?.Result == TestResult.Failed;
        await _context.Tracing.StopAsync(new()
        {
            Path = failed
                ? Path.Combine(AppContext.BaseDirectory, "TestResults",
                    $"{test.TestMethod?.MethodName}-{test.Test?.UniqueID[..8]}.zip")
                : null,
        });
        await _context.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
