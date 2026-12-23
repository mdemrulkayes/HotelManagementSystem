#nullable enable
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.Api.Infrastructure.Auth;

/// <summary>
/// Creates the roles that sign-up needs. It runs beside the app and retries, so a database that is down or not yet
/// migrated does not stop the API from starting. Removed with Identity in slice 2.
/// </summary>
public sealed class RoleSeeder : BackgroundService
{
    private static readonly string[] Roles = ["Developer", "Admin", "User"];
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _time;
    private readonly ILogger<RoleSeeder> _logger;

    public RoleSeeder(IServiceScopeFactory scopes, TimeProvider time, ILogger<RoleSeeder> logger)
    {
        _scopes = scopes;
        _time = time;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SeedAsync(stoppingToken);
                return;
            }
            catch (Exception exception)
            {
                // A failure that arrives while the host stops must not fault the shutdown.
                if (stoppingToken.IsCancellationRequested)
                    return;

                _logger.LogWarning(exception, "Creating the roles failed. Retrying in {Delay}", RetryDelay);
            }

            await Task.Delay(RetryDelay, _time, stoppingToken);
        }
    }

    private async Task SeedAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var name in Roles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await roles.RoleExistsAsync(name))
                continue;

            var result = await roles.CreateAsync(new IdentityRole(name));
            if (!result.Succeeded)
                throw new InvalidOperationException(
                    $"Role '{name}' was not created: {string.Join(", ", result.Errors.Select(e => e.Code))}");
        }
    }
}
