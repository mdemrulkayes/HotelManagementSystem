using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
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

    [Fact]
    public void The_catalogue_migration_renames_the_image_address_and_drops_nothing()
    {
        using var db = Context();
        var migrations = db.GetService<IMigrationsAssembly>();
        var type = migrations.Migrations.Single(m => m.Key.EndsWith("_Catalogue", StringComparison.Ordinal)).Value;

        var up = migrations.CreateMigration(type, db.Database.ProviderName!).UpOperations;

        var rename = Assert.Single(up.OfType<RenameColumnOperation>());
        Assert.Equal(("HotelRoomImages", "RoomImageUrl", "LegacyUrl"), (rename.Table, rename.Name, rename.NewName));
        Assert.Empty(up.OfType<DropColumnOperation>());
        Assert.Empty(up.OfType<DropTableOperation>());
        // Backfill first, then the columns become required and the unique index appears.
        var sql = up.OfType<SqlOperation>().Select(operation => operation.Sql).ToList();
        Assert.Contains(sql, text => text.Contains("N'Default hotel'") && text.Contains("N'Etc/UTC'"));
        Assert.Contains(sql, text => text.Contains("N'Standard'"));
        Assert.True(up.ToList().IndexOf(up.OfType<SqlOperation>().First())
            < up.ToList().IndexOf(up.OfType<AlterColumnOperation>().First()));
        Assert.True(up.ToList().IndexOf(up.OfType<AlterColumnOperation>().Last())
            < up.ToList().IndexOf(up.OfType<CreateIndexOperation>().Single(i => i.IsUnique && i.Table == "HotelRooms")));
    }

    [Fact]
    public void The_bookings_migration_renames_the_old_table_and_columns_and_drops_only_IsBooked()
    {
        using var db = Context();
        var migrations = db.GetService<IMigrationsAssembly>();
        var type = migrations.Migrations.Single(m => m.Key.EndsWith("_Bookings", StringComparison.Ordinal)).Value;

        var up = migrations.CreateMigration(type, db.Database.ProviderName!).UpOperations.ToList();

        var table = Assert.Single(up.OfType<RenameTableOperation>());
        Assert.Equal(("RoomOrderDetails", "Bookings"), (table.Name, table.NewName));
        Assert.Equal(
            ["CheckInDate>CheckIn", "CheckOutDate>CheckOut", "Email>GuestEmail", "IsPaymentSuccessful>LegacyIsPaid",
                "Name>GuestName", "TotalCost>Total"],
            up.OfType<RenameColumnOperation>().Select(rename => $"{rename.Name}>{rename.NewName}").Order());
        // No order table is dropped or created, so no row can be lost by a drop and add.
        Assert.Empty(up.OfType<DropTableOperation>());
        Assert.Equal("BookingStatusChanges", Assert.Single(up.OfType<CreateTableOperation>()).Name);
        Assert.Equal("HotelRooms.IsBooked", Assert.Single(up.OfType<DropColumnOperation>()) is var drop
            ? $"{drop.Table}.{drop.Name}" : "");
        // The user key order of architecture 3.2: nullable, new column, copy, then the narrow type with the key.
        var steps = up.Select((operation, index) => (operation, index)).ToList();
        int At<T>(Func<T, bool> match) where T : MigrationOperation =>
            steps.First(step => step.operation is T typed && match(typed)).index;
        var nullable = At<AlterColumnOperation>(a => a.Name == "UserId" && a.IsNullable && a.MaxLength is null);
        var legacy = At<AddColumnOperation>(a => a.Name == "LegacyUserId");
        var copy = At<SqlOperation>(o => o.Sql.Contains("LegacyUserId"));
        var narrow = At<AlterColumnOperation>(a => a.Name == "UserId" && a.MaxLength == 450);
        var key = At<AddForeignKeyOperation>(k => k.Name == "FK_Bookings_Users_UserId");
        Assert.True(nullable < legacy && legacy < copy && copy < narrow && narrow < key);
        // Existing rows are settled before any check exists.
        var settle = At<SqlOperation>(o => o.Sql.Contains("PaymentSettledUtc = SYSUTCDATETIME()") && o.Sql.Contains("Status = 0"));
        Assert.True(settle < At<AddCheckConstraintOperation>(_ => true));
    }

    [Fact]
    public void The_model_holds_the_booking_rules()
    {
        using var db = Context();
        var model = db.GetService<IDesignTimeModel>().Model;
        var booking = model.FindEntityType(typeof(Booking))!;

        Assert.Equal("Bookings", booking.GetTableName());
        Assert.Equal(
            ["CK_Bookings_Amounts", "CK_Bookings_Dates", "CK_Bookings_Guests", "CK_Bookings_RefundState",
                "CK_Bookings_Status", "CK_Bookings_TaxPercent", "CK_Bookings_Total"],
            booking.GetCheckConstraints().Select(c => c.Name).Order());
        Assert.All(booking.GetForeignKeys(), key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));
        Assert.All(model.FindEntityType(typeof(BookingStatusChange))!.GetForeignKeys(),
            key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));
        Assert.Equal("tinyint", booking.FindProperty(nameof(Booking.Status))!.GetColumnType());
        Assert.Equal("tinyint", booking.FindProperty(nameof(Booking.RefundState))!.GetColumnType());
        Assert.Equal("date", booking.FindProperty(nameof(Booking.CheckIn))!.GetColumnType());
        Assert.Equal((18, 2), (booking.FindProperty(nameof(Booking.Total))!.GetPrecision()!.Value,
            booking.FindProperty(nameof(Booking.Total))!.GetScale()!.Value));
        // Properties with a table default are never left out of an insert, so 0 stays 0 if the default changes.
        Assert.All([nameof(Booking.RefundAttempt), nameof(Booking.RefundTries)], name =>
        {
            var property = booking.FindProperty(name)!;
            Assert.Equal(0, property.GetDefaultValue());
            Assert.Equal(ValueGenerated.Never, property.ValueGenerated);
        });
        Assert.Equal(["IX_Bookings_HoldExpiresUtc", "IX_Bookings_PaymentIntentId", "IX_Bookings_RefundId",
                "IX_Bookings_RefundState_RefundNextTryUtc", "IX_Bookings_RoomId_CheckIn_CheckOut",
                "IX_Bookings_Status_HoldExpiresUtc", "IX_Bookings_StripeSessionId", "IX_Bookings_UserId_Id"],
            booking.GetIndexes().Select(i => i.GetDatabaseName()).Order());
        Assert.Equal(["PaymentIntentId", "RefundId"],
            booking.GetIndexes().Where(i => i.IsUnique).SelectMany(i => i.Properties.Select(p => p.Name)).Order());
        Assert.Null(model.FindEntityType(typeof(HotelRoom))!.FindProperty("IsBooked"));
    }

    [Fact]
    public void The_model_holds_the_catalogue_rules()
    {
        using var db = Context();
        var model = db.GetService<IDesignTimeModel>().Model;

        var hotel = model.FindEntityType(typeof(Hotel))!;
        Assert.Equal(["CK_Hotels_CancellationWindowDays", "CK_Hotels_TaxPercent"],
            hotel.GetCheckConstraints().Select(c => c.Name).Order());
        Assert.Equal(200, hotel.FindProperty(nameof(Hotel.Name))!.GetMaxLength());
        Assert.Equal(5, hotel.FindProperty(nameof(Hotel.TaxPercent))!.GetPrecision());

        var room = model.FindEntityType(typeof(HotelRoom))!;
        var unique = Assert.Single(room.GetIndexes(), index => index.IsUnique);
        Assert.Equal(["HotelId", "NormalizedName"], unique.Properties.Select(p => p.Name));
        Assert.Equal("[IsDeleted] = 0", unique.GetFilter());
        Assert.All(room.GetForeignKeys().Where(key => key.PrincipalEntityType.ClrType != typeof(object)),
            key => Assert.Equal(key.PrincipalEntityType.ClrType == typeof(Hotel) || key.PrincipalEntityType.ClrType == typeof(RoomType)
                ? DeleteBehavior.Restrict : key.DeleteBehavior, key.DeleteBehavior));

        var amenity = model.FindEntityType(typeof(RoomAmenity))!;
        Assert.Equal(DeleteBehavior.Cascade, amenity.GetForeignKeys().Single(k => k.PrincipalEntityType.ClrType == typeof(HotelRoom)).DeleteBehavior);
        Assert.Equal(DeleteBehavior.Restrict, amenity.GetForeignKeys().Single(k => k.PrincipalEntityType.ClrType == typeof(Amenity)).DeleteBehavior);
    }

    [Fact]
    public void The_demo_illustrations_are_small_png_files_embedded_in_DataAccess()
    {
        var assembly = typeof(CoreDbContext).Assembly;
        var names = assembly.GetManifestResourceNames().Where(n => n.StartsWith("DataAccess.DemoImages.")).ToList();

        Assert.True(names.Count >= 4);
        foreach (var name in names)
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            Assert.EndsWith(".png", name);
            Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A], bytes[..8]);
            Assert.InRange(bytes.Length, 1, 100_000);
        }
    }
}
