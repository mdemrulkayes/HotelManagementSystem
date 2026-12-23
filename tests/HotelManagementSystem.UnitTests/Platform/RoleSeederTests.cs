using System.Collections.Concurrent;
using HotelManagementSystem.Api.Infrastructure.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace HotelManagementSystem.UnitTests.Platform;

public sealed class RoleSeederTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static (RoleSeeder Seeder, ServiceProvider Services) Create(Store store)
    {
        var services = new ServiceCollection().AddLogging().AddSingleton<IRoleStore<IdentityRole>>(store);
        services.AddIdentityCore<IdentityUser>().AddRoles<IdentityRole>();
        var provider = services.BuildServiceProvider();
        var seeder = new RoleSeeder(provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System,
            NullLogger<RoleSeeder>.Instance);
        return (seeder, provider);
    }

    [Fact]
    public async Task Creates_the_missing_roles_once()
    {
        var store = new Store();
        store.Roles["ADMIN"] = new IdentityRole("Admin") { NormalizedName = "ADMIN" };
        var (seeder, services) = Create(store);
        await using var _ = services;

        await seeder.StartAsync(Token);
        await seeder.ExecuteTask!.WaitAsync(Token);

        Assert.Equal(["ADMIN", "DEVELOPER", "USER"], store.Roles.Keys.Order());
    }

    [Fact]
    public async Task A_database_failure_does_not_stop_the_host_and_stopping_ends_the_retries()
    {
        var store = new Store { Fail = true };
        var (seeder, services) = Create(store);
        await using var _ = services;

        await seeder.StartAsync(Token);
        Assert.False(seeder.ExecuteTask!.IsCompleted);
        await seeder.StopAsync(Token);

        Assert.True(seeder.ExecuteTask.IsCompleted);
        Assert.False(seeder.ExecuteTask.IsFaulted);
    }

    [Fact]
    public async Task A_failure_arriving_while_the_host_stops_does_not_fault_the_shutdown()
    {
        var store = new Store { Pending = new TaskCompletionSource<IdentityRole?>() };
        var (seeder, services) = Create(store);
        await using var _ = services;

        await seeder.StartAsync(Token);
        await store.Called.Task.WaitAsync(Token);
        var stopping = seeder.StopAsync(Token);
        store.Pending.SetException(new InvalidOperationException("connection lost"));
        await stopping;

        Assert.True(seeder.ExecuteTask!.IsCompletedSuccessfully);
    }

    private sealed class Store : IRoleStore<IdentityRole>
    {
        public ConcurrentDictionary<string, IdentityRole> Roles { get; } = new();
        public bool Fail { get; init; }
        public TaskCompletionSource<IdentityRole?>? Pending { get; init; }
        public TaskCompletionSource Called { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IdentityRole?> FindByNameAsync(string normalizedRoleName, CancellationToken cancellationToken)
        {
            Called.TrySetResult();
            if (Fail)
                throw new InvalidOperationException("database is down");

            return Pending?.Task ?? Task.FromResult(Roles.GetValueOrDefault(normalizedRoleName));
        }

        public Task<IdentityResult> CreateAsync(IdentityRole role, CancellationToken cancellationToken)
        {
            Roles[role.NormalizedName!] = role;
            return Task.FromResult(IdentityResult.Success);
        }

        public Task<IdentityRole?> FindByIdAsync(string roleId, CancellationToken cancellationToken) =>
            Task.FromResult<IdentityRole?>(null);

        public Task<string> GetRoleIdAsync(IdentityRole role, CancellationToken cancellationToken) =>
            Task.FromResult(role.Id);

        public Task<string?> GetRoleNameAsync(IdentityRole role, CancellationToken cancellationToken) =>
            Task.FromResult(role.Name);

        public Task SetRoleNameAsync(IdentityRole role, string? roleName, CancellationToken cancellationToken)
        {
            role.Name = roleName;
            return Task.CompletedTask;
        }

        public Task<string?> GetNormalizedRoleNameAsync(IdentityRole role, CancellationToken cancellationToken) =>
            Task.FromResult(role.NormalizedName);

        public Task SetNormalizedRoleNameAsync(IdentityRole role, string? normalizedName,
            CancellationToken cancellationToken)
        {
            role.NormalizedName = normalizedName;
            return Task.CompletedTask;
        }

        public Task<IdentityResult> UpdateAsync(IdentityRole role, CancellationToken cancellationToken) =>
            Task.FromResult(IdentityResult.Success);

        public Task<IdentityResult> DeleteAsync(IdentityRole role, CancellationToken cancellationToken) =>
            Task.FromResult(IdentityResult.Success);

        public void Dispose()
        {
        }
    }
}
