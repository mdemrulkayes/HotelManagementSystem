using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace HotelManagementSystem.UnitTests.Setup;

/// <summary>No connection is opened: these only read the model and the two migrations.</summary>
public sealed class EmailsReviewsModelTests
{
    private static CoreDbContext Context() => new(new DbContextOptionsBuilder<CoreDbContext>()
        .UseSqlServer("Server=unused;Database=unused").Options);

    private static List<MigrationOperation> Up(CoreDbContext db, string suffix)
    {
        var migrations = db.GetService<IMigrationsAssembly>();
        var type = migrations.Migrations.Single(m => m.Key.EndsWith(suffix, StringComparison.Ordinal)).Value;
        return migrations.CreateMigration(type, db.Database.ProviderName!).UpOperations.ToList();
    }

    [Fact]
    public void Each_migration_only_creates_its_own_table_and_indexes()
    {
        using var db = Context();

        foreach (var (suffix, table) in new[] { ("_Emails", "EmailMessages"), ("_Reviews", "Reviews") })
        {
            var up = Up(db, suffix);
            Assert.Equal(table, Assert.Single(up.OfType<CreateTableOperation>()).Name);
            // Nothing existing is altered, renamed, dropped or rewritten, so no old row can change.
            Assert.All(up, operation => Assert.True(operation is CreateTableOperation or CreateIndexOperation,
                $"{suffix} holds {operation.GetType().Name}"));
        }

        var migrations = db.Database.GetMigrations().ToList();
        Assert.Equal(["_Bookings", "_Emails", "_Reviews"],
            migrations.TakeLast(3).Select(m => m[m.IndexOf('_')..]));
    }

    [Fact]
    public void The_model_holds_the_email_rules()
    {
        using var db = Context();
        var email = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(EmailMessage))!;

        Assert.Equal(["CK_EmailMessages_Kind", "CK_EmailMessages_Status", "CK_EmailMessages_Tries"],
            email.GetCheckConstraints().Select(c => c.Name).Order());
        Assert.Equal(["IX_EmailMessages_BookingId_Kind", "IX_EmailMessages_Status_NextTryUtc"],
            email.GetIndexes().Select(i => i.GetDatabaseName()).Order());
        Assert.Equal(["BookingId", "Kind"], Assert.Single(email.GetIndexes(), i => i.IsUnique).Properties.Select(p => p.Name));
        Assert.All(email.GetForeignKeys(), key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));
        Assert.Equal("tinyint", email.FindProperty(nameof(EmailMessage.Kind))!.GetColumnType());
        Assert.Equal("tinyint", email.FindProperty(nameof(EmailMessage.Status))!.GetColumnType());
        Assert.Equal(500, email.FindProperty(nameof(EmailMessage.LastError))!.GetMaxLength());
        var tries = email.FindProperty(nameof(EmailMessage.Tries))!;
        Assert.Equal((0, ValueGenerated.Never), (tries.GetDefaultValue(), tries.ValueGenerated));
        Assert.Equal("datetime2", email.FindProperty(nameof(EmailMessage.CreatedUtc))!.GetColumnType());
    }

    [Fact]
    public void The_model_holds_the_review_rules()
    {
        using var db = Context();
        var review = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Review))!;

        Assert.Equal(["CK_Reviews_FirstName", "CK_Reviews_Stars", "CK_Reviews_Text"],
            review.GetCheckConstraints().Select(c => c.Name).Order());
        Assert.Equal(["IX_Reviews_BookingId", "IX_Reviews_HiddenByUserId", "IX_Reviews_RoomId_IsHidden_CreatedUtc"],
            review.GetIndexes().Select(i => i.GetDatabaseName()).Order());
        Assert.Equal(["BookingId"], Assert.Single(review.GetIndexes(), i => i.IsUnique).Properties.Select(p => p.Name));
        Assert.All(review.GetForeignKeys(), key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));
        Assert.Equal(3, review.GetForeignKeys().Count());
        Assert.Equal((1000, 100), (review.FindProperty(nameof(Review.Text))!.GetMaxLength(),
            review.FindProperty(nameof(Review.FirstName))!.GetMaxLength()));
        var hidden = review.FindProperty(nameof(Review.IsHidden))!;
        Assert.Equal((false, ValueGenerated.Never), (hidden.GetDefaultValue(), hidden.ValueGenerated));
    }
}
