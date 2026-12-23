using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace HotelManagementSystem.UnitTests.Setup;

/// <summary>No connection is opened: these only read the model and the migrations.</summary>
public sealed class MigrationTests
{
    private static CoreDbContext Context() => new(new DbContextOptionsBuilder<CoreDbContext>()
        .UseSqlServer("Server=unused;Database=unused").Options);

    [Fact]
    public void The_migrations_match_the_model()
    {
        using var db = Context();

        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public void The_baseline_migration_only_creates_UpgradeRuns()
    {
        using var db = Context();
        var migrations = db.GetService<IMigrationsAssembly>();
        var type = migrations.Migrations.Single(m => m.Key.EndsWith("_Net11Baseline", StringComparison.Ordinal)).Value;

        var operation = Assert.Single(migrations.CreateMigration(type, db.Database.ProviderName!).UpOperations);

        Assert.Equal("UpgradeRuns", Assert.IsType<CreateTableOperation>(operation).Name);
    }

    [Fact]
    public void The_identity_migration_only_drops_the_password_and_refresh_token_columns()
    {
        using var db = Context();
        var migrations = db.GetService<IMigrationsAssembly>();
        var type = migrations.Migrations.Single(m => m.Key.EndsWith("_ProviderIdentity", StringComparison.Ordinal)).Value;

        var drops = migrations.CreateMigration(type, db.Database.ProviderName!).UpOperations
            .Select(operation => Assert.IsType<DropColumnOperation>(operation))
            .Select(drop => $"{drop.Table}.{drop.Name}");

        Assert.Equal(["Users.PasswordHash", "Users.RefreshToken"], drops);
    }
}
