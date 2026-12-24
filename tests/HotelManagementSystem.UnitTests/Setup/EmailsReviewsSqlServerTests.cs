using DataAccess.Data;
using DataAccess.Setup;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace HotelManagementSystem.UnitTests.Setup;

/// <summary>
/// The Emails and Reviews migrations and the demo-reviews step, against a real SQL Server, only when
/// <c>HMS_TEST_SQL</c> holds a server connection string (no database). Each test creates and drops its own database.
/// </summary>
public sealed class EmailsReviewsSqlServerTests : IAsyncLifetime
{
    private const string BeforeEmails = "20261224081058_Bookings";

    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private readonly string? _server = Environment.GetEnvironmentVariable("HMS_TEST_SQL");
    private readonly string _database = $"HmsDbTest_{Guid.NewGuid():N}";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"hms-{Guid.NewGuid():N}");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string ConnectionString =>
        new SqlConnectionStringBuilder(_server) { InitialCatalog = _database }.ConnectionString;

    public ValueTask InitializeAsync()
    {
        Assert.SkipWhen(string.IsNullOrWhiteSpace(_server), "HMS_TEST_SQL is not set.");
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (string.IsNullOrWhiteSpace(_server))
            return;

        SqlConnection.ClearAllPools();
        await using var db = Context();
        await db.Database.EnsureDeletedAsync();
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private CoreDbContext Context() =>
        new(new DbContextOptionsBuilder<CoreDbContext>().UseSqlServer(ConnectionString).Options);

    private ServiceProvider Host(bool demo) => SetupHost.Create(ConnectionString, new()
    {
        ["Upgrade:BackupConfirmed"] = "true",
        ["Upgrade:ReportPath"] = Path.Combine(_folder, "upgrade-report.md"),
        ["Images:Root"] = Path.Combine(_folder, "images"),
        ["Seed:Demo"] = demo ? "true" : "false",
    }, new FixedTime(Now));

    private async Task MigrateToAsync(string? migration)
    {
        await using var db = Context();
        await db.GetService<IMigrator>().MigrateAsync(migration, Token);
    }

    private async Task<List<T>> QueryAsync<T>(string sql, Func<SqlDataReader, T> read)
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<T>();
        while (await reader.ReadAsync(Token))
            rows.Add(read(reader));
        return rows;
    }

    private async Task<Dictionary<string, int>> CountsAsync()
    {
        var tables = await QueryAsync("SELECT name FROM sys.tables WHERE name <> '__EFMigrationsHistory'", r => r.GetString(0));
        var counts = new Dictionary<string, int>();
        foreach (var table in tables)
            counts[table] = (await QueryAsync($"SELECT COUNT(*) FROM [{table}]", r => r.GetInt32(0))).Single();
        return counts;
    }

    private static List<(string Table, int Rows)> Sorted(IEnumerable<KeyValuePair<string, int>> counts) =>
        counts.Select(c => (c.Key, c.Value)).Order().ToList();

    /// <summary>One hotel, one room, one account and two bookings, written with the schema of the migration before.</summary>
    private async Task<(int First, int Second)> SeedAsync(CoreDbContext db)
    {
        var hotel = new Hotel { Name = "H", NormalizedName = "H", Address = "a", TimeZoneId = "Etc/UTC" };
        var room = new HotelRoom
        {
            Hotel = hotel, RoomType = new RoomType { Name = "T", NormalizedName = "T" }, Name = "R", NormalizedName = "R",
            Details = "d", Occupancy = 2, RegularRate = 10, SqrFt = 20,
        };
        db.Users.Add(new ApplicationUser { Id = "guest-A", UserName = "a", Email = "a@example.test" });
        Booking New(int day) => new()
        {
            Room = room, GuestName = "Ann", CheckIn = new DateOnly(2027, 1, day), CheckOut = new DateOnly(2027, 1, day + 2),
            Guests = 1, NightlyRate = 10, Subtotal = 20, Total = 20, Status = BookingStatus.Confirmed,
            CancellationWindowDays = 2, CreatedUtc = Now.UtcDateTime, UserId = "guest-A",
        };
        var (first, second) = (New(1), New(10));
        db.Bookings.AddRange(first, second);
        await db.SaveChangesAsync(Token);
        return (first.Id, second.Id);
    }

    [Fact]
    public async Task Upgrading_an_old_database_keeps_every_row_and_adds_two_empty_tables()
    {
        await MigrateToAsync(BeforeEmails);
        await using (var db = Context())
            await SeedAsync(db);
        var before = await CountsAsync();
        var sums = await QueryAsync("SELECT Id, Total, RowVersion FROM dbo.Bookings ORDER BY Id",
            r => (r.GetInt32(0), r.GetDecimal(1), Convert.ToHexString(r.GetFieldValue<byte[]>(2))));

        await MigrateToAsync(null);

        var after = await CountsAsync();
        Assert.Equal(Sorted(before), Sorted(after.Where(t => t.Key is not ("EmailMessages" or "Reviews"))));
        Assert.Equal(0, after["EmailMessages"]);
        Assert.Equal(0, after["Reviews"]);
        Assert.Equal(sums, await QueryAsync("SELECT Id, Total, RowVersion FROM dbo.Bookings ORDER BY Id",
            r => (r.GetInt32(0), r.GetDecimal(1), Convert.ToHexString(r.GetFieldValue<byte[]>(2)))));
        await using var check = Context();
        Assert.Empty(await check.Database.GetPendingMigrationsAsync(Token));
    }

    [Fact]
    public async Task Emails_are_valid_once_per_booking_and_kind_and_keep_their_booking()
    {
        await MigrateToAsync(null);
        await using var db = Context();
        var (first, second) = await SeedAsync(db);

        EmailMessage New(int booking, Action<EmailMessage>? change = null)
        {
            var email = new EmailMessage { BookingId = booking, Kind = EmailKind.Confirmation, CreatedUtc = Now.UtcDateTime };
            change?.Invoke(email);
            return email;
        }

        async Task Rejected(EmailMessage email)
        {
            db.EmailMessages.Add(email);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Token));
            db.Entry(email).State = EntityState.Detached;
        }

        var good = New(first);
        db.EmailMessages.Add(good);
        await db.SaveChangesAsync(Token);
        // The default status is Pending, tries are 0, and an explicit 0 or a later table default cannot change that.
        Assert.Equal((EmailStatus.Pending, 0), (good.Status, good.Tries));
        // One row per booking and kind; the other kind and another booking are fine.
        await Rejected(New(first));
        db.EmailMessages.AddRange(New(first, e => e.Kind = EmailKind.Cancellation), New(second));
        await db.SaveChangesAsync(Token);

        await Rejected(New(first, e => e.Kind = EmailKind.Cancellation));
        await Rejected(New(second, e => { e.Kind = (EmailKind)0; }));
        await Rejected(New(second, e => { e.Kind = (EmailKind)3; }));
        await Rejected(New(second, e => { e.Kind = EmailKind.Cancellation; e.Status = (EmailStatus)0; }));
        await Rejected(New(second, e => { e.Kind = EmailKind.Cancellation; e.Status = (EmailStatus)6; }));
        await Rejected(New(second, e => { e.Kind = EmailKind.Cancellation; e.Tries = -1; }));
        await Rejected(New(second, e => { e.Kind = EmailKind.Cancellation; e.LastError = new string('x', 501); }));
        await Rejected(New(9999, e => e.Kind = EmailKind.Cancellation));
        // A booking with an email cannot be deleted.
        await using var other = Context();
        await Assert.ThrowsAsync<SqlException>(() =>
            other.Database.ExecuteSqlAsync($"DELETE dbo.Bookings WHERE Id = {first}", Token));
    }

    [Fact]
    public async Task Reviews_are_valid_one_per_booking_and_keep_booking_room_and_admin()
    {
        await MigrateToAsync(null);
        await using var db = Context();
        var (first, second) = await SeedAsync(db);
        var room = await db.Bookings.Where(b => b.Id == first).Select(b => b.RoomId).SingleAsync(Token);

        Review New(int booking, Action<Review>? change = null)
        {
            var review = new Review
            {
                BookingId = booking, RoomId = room, Stars = 5, Text = "Good", FirstName = "Ann", CreatedUtc = Now.UtcDateTime,
            };
            change?.Invoke(review);
            return review;
        }

        async Task Rejected(Review review)
        {
            await using var fresh = Context();
            fresh.Reviews.Add(review);
            await Assert.ThrowsAsync<DbUpdateException>(() => fresh.SaveChangesAsync(Token));
        }

        var good = New(first);
        db.Reviews.Add(good);
        await db.SaveChangesAsync(Token);
        Assert.False(good.IsHidden);
        await Rejected(New(first));
        await Rejected(New(second, r => r.Stars = 0));
        await Rejected(New(second, r => r.Stars = 6));
        await Rejected(New(second, r => r.Text = ""));
        await Rejected(New(second, r => r.Text = "   "));
        await Rejected(New(second, r => r.FirstName = ""));
        await Rejected(New(second, r => r.Text = new string('x', 1001)));
        await Rejected(New(second, r => r.FirstName = new string('x', 101)));
        await Rejected(New(second, r => r.RoomId = 9999));
        await Rejected(New(9999));
        await Rejected(New(second, r => r.HiddenByUserId = "no-such-user"));
        // The limits themselves are valid, and a hidden review keeps who hid it.
        db.Reviews.Add(New(second, r =>
        {
            r.Stars = 1; r.Text = new string('x', 1000); r.FirstName = new string('n', 100);
            r.IsHidden = true; r.HiddenByUserId = "guest-A";
        }));
        await db.SaveChangesAsync(Token);

        await using var other = Context();
        await Assert.ThrowsAsync<SqlException>(() =>
            other.Database.ExecuteSqlAsync($"DELETE dbo.Bookings WHERE Id = {first}", Token));
        await Assert.ThrowsAsync<SqlException>(() =>
            other.Database.ExecuteSqlAsync($"DELETE dbo.HotelRooms WHERE Id = {room}", Token));
        await Assert.ThrowsAsync<SqlException>(() =>
            other.Database.ExecuteSqlAsync($"DELETE dbo.Users WHERE Id = N'guest-A'", Token));
    }

    [Fact]
    public async Task Demo_reviews_are_added_once_for_demo_data_and_a_repeat_changes_nothing()
    {
        await using var services = Host(demo: true);
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));
        var first = await CountsAsync();
        var rows = await QueryAsync("SELECT Id, BookingId, RoomId, Stars, Text, CreatedUtc FROM dbo.Reviews ORDER BY Id",
            r => (r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetString(4), r.GetDateTime(5)));

        Assert.Equal(6, first["Bookings"]);
        Assert.Equal(5, first["Reviews"]);
        Assert.Equal(6, first["BookingStatusChanges"]);
        Assert.Equal(0, first["EmailMessages"]);
        await using (var db = Context())
        {
            Assert.Contains("demo-reviews", await db.UpgradeRuns.Select(r => r.Step).ToListAsync(Token));
            // Finished stays, no account, no payment claimed, in the past, and the room keeps one review per stay.
            var bookings = await db.Bookings.ToListAsync(Token);
            Assert.All(bookings, b =>
            {
                Assert.Equal((BookingStatus.CheckedOut, null, null), (b.Status, b.UserId, b.PaymentReceivedUtc));
                Assert.EndsWith(DemoReviewsStepEmailDomain, b.GuestEmail);
                Assert.True(b.CheckOut < new DateOnly(2026, 12, 24));
            });
            Assert.All(await db.Reviews.Include(r => r.Booking).ToListAsync(Token),
                r => Assert.Equal(r.RoomId, r.Booking!.RoomId));
        }

        // A second and third run, and a run that was not asked for demo data, add nothing.
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));
        await using var again = Host(demo: true);
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(again));
        await using var off = Host(demo: false);
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(off));
        Assert.Equal(Sorted(first), Sorted(await CountsAsync()));
        Assert.Equal(rows, await QueryAsync("SELECT Id, BookingId, RoomId, Stars, Text, CreatedUtc FROM dbo.Reviews ORDER BY Id",
            r => (r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetString(4), r.GetDateTime(5))));
    }

    private const string DemoReviewsStepEmailDomain = "@demo.invalid";

    [Fact]
    public async Task Demo_reviews_are_not_added_without_the_setting_or_to_real_data()
    {
        // Demo data off: no demo step is recorded and nothing is added.
        await using (var off = Host(demo: false))
            Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(off));
        var counts = await CountsAsync();
        await using (var db = Context())
            Assert.DoesNotContain("demo-reviews", await db.UpgradeRuns.Select(r => r.Step).ToListAsync(Token));

        // Real hotels exist, so demo-seed does not apply; demo-reviews must not either, and real rows stay.
        await using (var db = Context())
            await SeedAsync(db);
        var real = await CountsAsync();
        await using var on = Host(demo: true);
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(on));

        Assert.Equal(Sorted(real), Sorted(await CountsAsync()));
        await using var check = Context();
        var steps = await check.UpgradeRuns.Select(r => r.Step).ToListAsync(Token);
        Assert.DoesNotContain("demo-seed", steps);
        Assert.DoesNotContain("demo-reviews", steps);
        Assert.NotEqual(counts["Bookings"], real["Bookings"]);
    }
}
