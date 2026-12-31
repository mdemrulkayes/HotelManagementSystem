using DataAccess.Data;
using DataAccess.Setup;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace HotelManagementSystem.UnitTests.Setup;

/// <summary>
/// The Bookings migration and the bookings step, against a real SQL Server, only when <c>HMS_TEST_SQL</c> holds a
/// server connection string (no database). Each test creates and drops its own database.
/// </summary>
public sealed class BookingsSqlServerTests : IAsyncLifetime
{
    private const string BeforeBookings = "20261224065618_Catalogue";

    // 2026-12-24 12:00 UTC is already 25 December at Kiritimati (UTC+14) and still 24 December at Pago Pago (UTC-11).
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private readonly string? _server = Environment.GetEnvironmentVariable("HMS_TEST_SQL");
    private readonly string _database = $"HmsDbTest_{Guid.NewGuid():N}";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"hms-{Guid.NewGuid():N}");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string ConnectionString =>
        new SqlConnectionStringBuilder(_server) { InitialCatalog = _database }.ConnectionString;

    private string ReportFile => Path.Combine(_folder, "upgrade-report.md");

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

    private ServiceProvider Host() => SetupHost.Create(ConnectionString, new()
    {
        ["Upgrade:BackupConfirmed"] = "true",
        ["Upgrade:ReportPath"] = ReportFile,
        ["Images:Root"] = Path.Combine(_folder, "images"),
    }, new FixedTime(Now));

    private async Task MigrateToAsync(string migration)
    {
        await using var db = Context();
        await db.GetService<IMigrator>().MigrateAsync(migration, Token);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var db = Context();
        await db.Database.ExecuteSqlRawAsync(sql, Token);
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

    /// <summary>Two hotels in far-apart zones, three rooms (one deleted) and two accounts, before the Bookings migration.</summary>
    private async Task SeedCatalogueAsync()
    {
        await ExecuteAsync(
            """
            INSERT dbo.Hotels (Name, NormalizedName, Address, TimeZoneId, TaxPercent, CancellationWindowDays, IsActive)
            VALUES (N'East', N'EAST', N'a', N'Pacific/Kiritimati', 0, 2, 1), (N'West', N'WEST', N'b', N'Pacific/Pago_Pago', 0, 2, 1);
            INSERT dbo.RoomTypes (Name, NormalizedName) VALUES (N'Standard', N'STANDARD');
            SET IDENTITY_INSERT dbo.HotelRooms ON;
            INSERT dbo.HotelRooms (Id, Name, Occupancy, RegularRate, Details, SqrFt, IsActive, IsBooked, IsDeleted,
                CreatedDate, UpdatedDate, DeletedDate, HotelId, RoomTypeId, NormalizedName)
            VALUES (1, N'R1', 2, 10, N'd', 20, 1, 1, 0, SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME(), 1, 1, N'R1'),
                   (2, N'R2', 2, 10, N'd', 20, 1, 0, 0, SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME(), 2, 1, N'R2'),
                   (3, N'R3', 2, 10, N'd', 20, 0, 0, 1, SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME(), 1, 1, N'R3');
            SET IDENTITY_INSERT dbo.HotelRooms OFF;
            INSERT dbo.Users (Id, UserName, Email, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled,
                AccessFailedCount, IsDeleted, UserType)
            VALUES (N'guest-A', N'a', N'a@example.test', 1, 0, 0, 0, 0, 0, 0), (N'guest-B', N'b', N'b@example.test', 1, 0, 0, 0, 0, 1, 0);
            """);
    }

    private Task OrderAsync(int id, string? user, int room, string checkIn, string checkOut, long total, bool paid,
        string? session) => ExecuteAsync(
        "SET IDENTITY_INSERT dbo.RoomOrderDetails ON; INSERT dbo.RoomOrderDetails (Id, UserId, StripeSessionId, CheckInDate, "
        + "CheckOutDate, TotalCost, RoomId, IsPaymentSuccessful, Name, Email) VALUES "
        + $"({id}, {Sql(user)}, {Sql(session)}, '{checkIn}', '{checkOut}', {total}, {room}, {(paid ? 1 : 0)}, "
        + $"N'Guest {id}', N'g{id}@example.test'); SET IDENTITY_INSERT dbo.RoomOrderDetails OFF;");

    private static string Sql(string? value) => value is null ? "NULL" : "N'" + value.Replace("'", "''") + "'";

    /// <summary>Awkward old orders; the comments say what each one is for.</summary>
    private async Task SeedOrdersAsync()
    {
        // Room 1 is at the east hotel (today 25 Dec), room 2 at the west hotel (today 24 Dec), room 3 is deleted.
        await OrderAsync(1, "guest-A", 1, "2027-01-10", "2027-01-13", 330, true, "cs_1");
        await OrderAsync(2, "guest-A", 1, "2027-01-10", "2027-01-13", 330, false, "cs_2"); // unpaid, has a session
        await OrderAsync(3, "GUEST-a", 2, "2027-05-01", "2027-05-03", 220, true, "cs_3"); // differs by case
        await OrderAsync(4, "nobody", 1, "2027-01-11", "2027-01-14", 330, true, "cs_4"); // no account; overlaps 1
        await OrderAsync(5, "guest-B", 2, "2027-02-05", "2027-02-02", 1, true, "cs_5"); // reversed
        await OrderAsync(6, "guest-B", 2, "2025-03-03", "2025-03-03", 5, true, "cs_6"); // equal, long past
        await OrderAsync(7, "guest-A", 2, "2027-03-01T14:30:00", "2027-03-04T23:59:59.9999999", 440, true, "cs_7");
        await OrderAsync(8, "guest-A", 2, "2027-06-01", "2027-06-02", -50, false, ""); // negative, empty session
        await OrderAsync(9, "guest-A", 3, "2027-04-01", "2027-04-03", -75, true, "cs_9"); // negative, deleted room
        await OrderAsync(10, "guest-A", 2, "2027-04-10", "2027-04-12", 200, false, "cs_dup"); // repeated session
        await OrderAsync(11, "guest-A", 2, "2027-04-10", "2027-04-12", 200, true, "cs_dup");
        await OrderAsync(12, "guest-A", 3, "2027-05-01", "2027-05-02", 100, false, new string('s', 300)); // too long
        await OrderAsync(13, "guest-A", 3, "2027-06-01", "2027-06-02", 100, true, new string('t', 255)); // fits
        await OrderAsync(14, "guest-A", 3, "2027-07-01", "2027-07-02", 9_999_999_999_999_999, false, "cs_14"); // huge
        await OrderAsync(15, "", 2, "2028-01-01", "2028-01-02", 80, true, "cs_15"); // empty user
        await OrderAsync(16, "guest-A", 1, "2026-12-22", "2026-12-25", 300, true, "cs_16"); // out today at the east hotel
        await OrderAsync(17, "guest-A", 2, "2026-12-23", "2026-12-25", 200, true, "cs_17"); // out tomorrow at the west hotel
        await OrderAsync(18, new string('u', 600), 2, "2028-02-01", "2028-02-02", 10, false, "cs_18"); // user too long for a key
    }

    [Fact]
    public async Task Awkward_old_orders_are_renamed_not_replaced_and_every_row_and_total_stays()
    {
        await MigrateToAsync(BeforeBookings);
        await SeedCatalogueAsync();
        await SeedOrdersAsync();
        var before = await CountsAsync();
        var old = await QueryAsync(
            "SELECT Id, UserId, RoomId, StripeSessionId, CheckInDate, CheckOutDate, TotalCost, IsPaymentSuccessful, Name, Email "
            + "FROM dbo.RoomOrderDetails ORDER BY Id",
            r => (r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.GetString(3), r.GetDateTime(4), r.GetDateTime(5),
                r.GetInt64(6), r.GetBoolean(7), r.GetString(8), r.GetString(9)));
        var oldSum = (await QueryAsync("SELECT SUM(TotalCost) FROM dbo.RoomOrderDetails", r => r.GetInt64(0))).Single();

        await MigrateToAsync(null!);

        var after = await CountsAsync();
        Assert.Equal(before.Where(t => t.Key != "RoomOrderDetails").Select(t => (t.Key, t.Value)).Order(),
            after.Where(t => t.Key is not ("Bookings" or "BookingStatusChanges" or "EmailMessages" or "Reviews")).Select(t => (t.Key, t.Value)).Order());
        Assert.Equal(before["RoomOrderDetails"], after["Bookings"]);
        Assert.Equal(0, after["BookingStatusChanges"]);
        Assert.Equal(oldSum, (await QueryAsync("SELECT SUM(Total) FROM dbo.Bookings", r => r.GetDecimal(0))).Single());

        var rows = await QueryAsync(
            "SELECT Id, UserId, LegacyUserId, RoomId, StripeSessionId, CheckIn, CheckOut, Total, LegacyIsPaid, GuestName, "
            + "GuestEmail, Status, Subtotal, Tax, TaxPercent, CancellationWindowDays, PaymentSettledUtc, NeedsReview, "
            + "ReviewNote, RefundState FROM dbo.Bookings ORDER BY Id",
            r => new
            {
                Id = r.GetInt32(0), User = r.IsDBNull(1) ? null : r.GetString(1), Legacy = r.IsDBNull(2) ? null : r.GetString(2),
                Room = r.GetInt32(3), Session = r.IsDBNull(4) ? null : r.GetString(4), In = r.GetDateTime(5),
                Out = r.GetDateTime(6), Total = r.GetDecimal(7), Paid = r.GetBoolean(8), Name = r.GetString(9),
                Email = r.GetString(10), Status = r.GetByte(11), Subtotal = r.GetDecimal(12), Tax = r.GetDecimal(13),
                TaxPercent = r.GetDecimal(14), Window = r.GetInt32(15), Settled = !r.IsDBNull(16), Review = r.GetBoolean(17),
                Note = r.IsDBNull(18) ? null : r.GetString(18), Refund = r.GetByte(19),
            });
        Assert.Equal(old.Count, rows.Count);
        foreach (var (was, now) in old.Zip(rows))
        {
            // Values stay; dates lose only their time of day.
            Assert.Equal((was.Item1, was.Item3, was.Item9, was.Item10, was.Item8, was.Item7),
                (now.Id, now.Room, now.Name, now.Email, now.Paid, (long)now.Total));
            Assert.Equal((was.Item5.Date, was.Item6.Date), (now.In, now.Out));
            Assert.Equal(was.Item7, (long)now.Subtotal);
            Assert.Equal((0m, 0m, 2, (byte)0, (byte)0, true, false),
                (now.Tax, now.TaxPercent, now.Window, now.Status, now.Refund, now.Settled, now.Review));
        }

        // The user key: a match keeps (or takes) the account's own id, anything else moves to LegacyUserId.
        Assert.Equal(["guest-A", "guest-A", "guest-A", null, "guest-B"], rows.Take(5).Select(r => r.User));
        Assert.Equal([null, null, null, "nobody", null], rows.Take(5).Select(r => r.Legacy));
        Assert.Equal((null, ""), (rows[14].User, rows[14].Legacy));
        Assert.Equal((null, new string('u', 600)), (rows[17].User, rows[17].Legacy));
        // Only the session that cannot fit is removed, and the notes name what was reduced.
        Assert.Null(rows[11].Session);
        Assert.Equal(new string('t', 255), rows[12].Session);
        Assert.Equal("", rows[7].Session);
        Assert.Contains("[session]", rows[11].Note);
        Assert.Contains("[time] Check-in 2027-03-01T14:30:00", rows[6].Note);
        Assert.Contains("2027-03-04T23:59:59.9999999", rows[6].Note);
        Assert.Null(rows[0].Note);
    }

    [Fact]
    public async Task The_migration_leaves_the_schema_as_the_model_describes_it()
    {
        await MigrateToAsync(BeforeBookings);
        await SeedCatalogueAsync();
        await SeedOrdersAsync();

        await MigrateToAsync(null!);

        Assert.Empty(await QueryAsync("SELECT name FROM sys.objects WHERE name LIKE '%RoomOrderDetails%'", r => r.GetString(0)));
        Assert.Equal("PK_Bookings", (await QueryAsync(
            "SELECT name FROM sys.key_constraints WHERE parent_object_id = OBJECT_ID('dbo.Bookings')",
            r => r.GetString(0))).Single());
        Assert.DoesNotContain("IsBooked", await QueryAsync(
            "SELECT name FROM sys.columns WHERE object_id = OBJECT_ID('dbo.HotelRooms')", r => r.GetString(0)));
        // No default constraint is left, except the two the model declares.
        Assert.Equal(["RefundAttempt", "RefundTries"], await QueryAsync(
            "SELECT c.name FROM sys.default_constraints d JOIN sys.columns c ON c.object_id = d.parent_object_id "
            + "AND c.column_id = d.parent_column_id WHERE d.parent_object_id = OBJECT_ID('dbo.Bookings') ORDER BY c.name",
            r => r.GetString(0)));
        // Every foreign key of the table is Restrict (no action).
        Assert.All(await QueryAsync(
            "SELECT delete_referential_action FROM sys.foreign_keys WHERE parent_object_id IN "
            + "(OBJECT_ID('dbo.Bookings'), OBJECT_ID('dbo.BookingStatusChanges'))", r => r.GetByte(0)),
            action => Assert.Equal((byte)0, action));
        Assert.Equal(["IX_Bookings_HoldExpiresUtc", "IX_Bookings_PaymentIntentId", "IX_Bookings_RefundId",
                "IX_Bookings_RefundState_RefundNextTryUtc", "IX_Bookings_RoomId_CheckIn_CheckOut",
                "IX_Bookings_Status_HoldExpiresUtc", "IX_Bookings_StripeSessionId", "IX_Bookings_UserId_Id", "PK_Bookings"],
            await QueryAsync("SELECT name FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.Bookings') ORDER BY name",
                r => r.GetString(0)));
        await using var db = Context();
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task A_total_that_does_not_fit_stops_the_migration_before_anything_changes()
    {
        await MigrateToAsync(BeforeBookings);
        await SeedCatalogueAsync();
        await SeedOrdersAsync();
        await OrderAsync(19, "guest-A", 1, "2029-01-01", "2029-01-02", 10_000_000_000_000_000, false, "cs_19");
        var before = await CountsAsync();

        var failure = await Assert.ThrowsAsync<SqlException>(() => MigrateToAsync(null!));

        Assert.Contains("10^16", failure.Message);
        Assert.Equal(before, await CountsAsync());
        Assert.Contains("RoomOrderDetails", before.Keys);
        await using var db = Context();
        // The failed migration and the ones after it stay pending.
        Assert.Contains("20261224081058_Bookings", await db.Database.GetPendingMigrationsAsync(Token));
    }

    [Fact]
    public async Task The_step_maps_each_status_with_the_hotels_own_today_and_flags_conflicts()
    {
        await MigrateToAsync(BeforeBookings);
        await SeedCatalogueAsync();
        await SeedOrdersAsync();
        await using var services = Host();

        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));

        await using var db = Context();
        var bookings = await db.Bookings.AsNoTracking().OrderBy(b => b.Id).ToDictionaryAsync(b => b.Id, Token);
        // Paid, out on or before the hotel's today: CheckedOut. Other paid: Confirmed. Unpaid: Expired.
        var expected = new Dictionary<int, BookingStatus>
        {
            [1] = BookingStatus.Confirmed, [2] = BookingStatus.Expired, [3] = BookingStatus.Confirmed,
            [4] = BookingStatus.Confirmed, [5] = BookingStatus.Confirmed, [6] = BookingStatus.CheckedOut,
            [7] = BookingStatus.Confirmed, [8] = BookingStatus.Expired, [9] = BookingStatus.Confirmed,
            [10] = BookingStatus.Expired, [11] = BookingStatus.Confirmed, [12] = BookingStatus.Expired,
            [13] = BookingStatus.Confirmed, [14] = BookingStatus.Expired, [15] = BookingStatus.Confirmed,
            [16] = BookingStatus.CheckedOut, [17] = BookingStatus.Confirmed, [18] = BookingStatus.Expired,
        };
        Assert.Equal(expected, bookings.ToDictionary(b => b.Key, b => b.Value.Status));

        // Marked for review: overlaps (1, 4), no nights (5, 6), negative totals (8, 9). Nothing else.
        Assert.Equal([1, 4, 5, 6, 8, 9], bookings.Values.Where(b => b.NeedsReview).Select(b => b.Id));
        Assert.Contains("Overlaps HB-000004", bookings[1].ReviewNote);
        Assert.Contains("Overlaps HB-000001", bookings[4].ReviewNote);
        Assert.Contains("Check-out is not after check-in", bookings[5].ReviewNote);
        Assert.Contains("Check-out is not after check-in", bookings[6].ReviewNote);
        Assert.Contains("Negative total", bookings[8].ReviewNote);
        Assert.Contains("Negative total", bookings[9].ReviewNote);
        // The note the migration left is gone from rows that need no review, and no value was touched.
        Assert.All(bookings.Values.Where(b => !b.NeedsReview), b => Assert.Null(b.ReviewNote));
        Assert.Equal(new DateOnly(2027, 3, 1), bookings[7].CheckIn);
        Assert.Equal(new DateOnly(2027, 3, 4), bookings[7].CheckOut);
        Assert.Equal(9_999_999_999_999_999m, bookings[14].Total);
        Assert.All(bookings.Values, b => Assert.Null(b.PaymentReceivedUtc));

        // History: one change by System per mapped booking.
        var history = await db.BookingStatusChanges.AsNoTracking().ToListAsync(Token);
        Assert.Equal(18, history.Count);
        Assert.All(history, h => Assert.Equal(("System", Now.UtcDateTime), (h.ActorName, h.AtUtc)));
        Assert.Equal(expected, history.ToDictionary(h => h.BookingId, h => h.Status!.Value));

        var report = await File.ReadAllTextAsync(ReportFile, Token);
        Assert.Contains("2 CheckedOut", report);
        Assert.Contains("Confirmed bookings that overlap another booking", report);
        Assert.Contains("HB-000001 (room 1, 2027-01-10 to 2027-01-13) overlaps HB-000004", report);
        Assert.Contains("HB-000005 (room 2): check-in 2027-02-05, check-out 2027-02-02", report);
        Assert.Contains("HB-000006 (room 2): check-in 2025-03-03, check-out 2025-03-03", report);
        Assert.Contains("HB-000008 (room 2): -50.00", report);
        Assert.Contains("HB-000009 (room 3): -75.00", report);
        Assert.Contains("HB-000004: user 'nobody'", report);
        Assert.Contains("HB-000015: user ''", report);
        Assert.Contains("HB-000002: session cs_2", report);
        Assert.Contains("HB-000010: session cs_dup", report);
        Assert.Contains("session cs_dup: HB-000010, HB-000011", report);
        Assert.Contains("HB-000007: Check-in 2027-03-01T14:30:00", report);
        Assert.Contains("HB-000012: A payment session id of 300 characters was removed", report);
        // The empty session of order 8 is not a session to check in Stripe.
        Assert.DoesNotContain("HB-000008: session", report);
        Assert.DoesNotContain("@", report.Split("\n## ").Single(s => s.StartsWith("bookings", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task The_step_runs_once_and_a_second_setup_changes_nothing()
    {
        await MigrateToAsync(BeforeBookings);
        await SeedCatalogueAsync();
        await SeedOrdersAsync();
        await using var services = Host();
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));
        var bookings = await QueryAsync("SELECT Id, Status, NeedsReview, ReviewNote FROM dbo.Bookings ORDER BY Id",
            r => (r.GetInt32(0), r.GetByte(1), r.GetBoolean(2), r.IsDBNull(3) ? null : r.GetString(3)));
        var runs = await QueryAsync("SELECT Step, CompletedUtc, Report FROM dbo.UpgradeRuns ORDER BY Step",
            r => (r.GetString(0), r.GetDateTime(1), r.GetString(2)));

        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));

        Assert.Contains("bookings", runs.Select(run => run.Item1));
        Assert.Equal(bookings, await QueryAsync("SELECT Id, Status, NeedsReview, ReviewNote FROM dbo.Bookings ORDER BY Id",
            r => (r.GetInt32(0), r.GetByte(1), r.GetBoolean(2), r.IsDBNull(3) ? null : r.GetString(3))));
        Assert.Equal(runs, await QueryAsync("SELECT Step, CompletedUtc, Report FROM dbo.UpgradeRuns ORDER BY Step",
            r => (r.GetString(0), r.GetDateTime(1), r.GetString(2))));
        Assert.Equal(18, (await QueryAsync("SELECT COUNT(*) FROM dbo.BookingStatusChanges", r => r.GetInt32(0))).Single());
    }

    [Fact]
    public async Task A_database_without_orders_gets_the_tables_and_a_quiet_step()
    {
        await using var services = Host();

        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));

        await using var db = Context();
        Assert.Empty(await db.Bookings.ToListAsync(Token));
        Assert.Contains("bookings", await db.UpgradeRuns.Select(run => run.Step).ToListAsync(Token));
        Assert.Contains("Nothing needed attention.", await File.ReadAllTextAsync(ReportFile, Token));
    }

    [Fact]
    public async Task The_checks_keep_new_bookings_valid_and_exempt_only_old_ones()
    {
        await MigrateToAsync(BeforeBookings);
        await SeedCatalogueAsync();
        await SeedOrdersAsync();
        await using var services = Host();
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));
        await using var db = Context();

        Booking New(Action<Booking>? change = null)
        {
            var booking = new Booking
            {
                RoomId = 1, GuestName = "Ann", CheckIn = new DateOnly(2030, 1, 1), CheckOut = new DateOnly(2030, 1, 3),
                Guests = 2, NightlyRate = 100, TaxPercent = 10, Subtotal = 200, Tax = 20, Total = 220,
                CancellationWindowDays = 2, Status = BookingStatus.Pending, CreatedUtc = Now.UtcDateTime,
            };
            change?.Invoke(booking);
            return booking;
        }

        async Task Rejected(Action<Booking> change)
        {
            var booking = New(change);
            db.Bookings.Add(booking);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Token));
            db.Entry(booking).State = EntityState.Detached;
        }

        await Rejected(b => b.CheckOut = b.CheckIn);
        await Rejected(b => b.Guests = 0);
        await Rejected(b => b.TaxPercent = 101);
        await Rejected(b => b.Total = 221);
        await Rejected(b => b.Tax = -20);
        await Rejected(b => { b.Subtotal = -200; b.Total = -180; });
        await Rejected(b => b.NightlyRate = -1);
        await Rejected(b => b.Status = (BookingStatus)7);
        await Rejected(b => b.RefundState = (RefundState)4);
        await Rejected(b => b.UserId = "no-such-user");
        // The legacy flag lifts only the date and amount rules.
        db.Bookings.Add(New(b => { b.LegacyIsPaid = true; b.CheckOut = b.CheckIn; b.Subtotal = -200; b.Total = -180; }));
        await db.SaveChangesAsync(Token);

        var good = New(b => { b.RefundAttempt = 0; b.PaymentIntentId = "pi_1"; b.RefundId = "re_1"; });
        db.Bookings.Add(good);
        await db.SaveChangesAsync(Token);
        Assert.NotEmpty(good.RowVersion);
        // Unique only when set.
        db.Bookings.AddRange(New(), New());
        await db.SaveChangesAsync(Token);
        await Rejected(b => b.PaymentIntentId = "pi_1");
        await Rejected(b => b.RefundId = "re_1");

        // A room with bookings cannot be deleted, and nor can a booking with history.
        await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync("DELETE dbo.HotelRooms WHERE Id = 1"));
        db.BookingStatusChanges.Add(new BookingStatusChange { BookingId = good.Id, Status = BookingStatus.Pending, AtUtc = Now.UtcDateTime });
        await db.SaveChangesAsync(Token);
        await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync($"DELETE dbo.Bookings WHERE Id = {good.Id}"));
    }
}
