using DataAccess.Data;
using DataAccess.Setup;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace HotelManagementSystem.UnitTests.Setup;

/// <summary>
/// The Catalogue migration and the catalogue and demo-seed steps, against a real SQL Server, only when
/// <c>HMS_TEST_SQL</c> holds a server connection string (no database). Each test creates and drops its own database.
/// </summary>
public sealed class CatalogueSqlServerTests : IAsyncLifetime
{
    private const string BeforeCatalogue = "20261223020209_ProviderIdentity";

    private readonly string? _server = Environment.GetEnvironmentVariable("HMS_TEST_SQL");
    private readonly string _database = $"HmsDbTest_{Guid.NewGuid():N}";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"hms-{Guid.NewGuid():N}");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Images => Path.Combine(_folder, "images");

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

    private ServiceProvider Host(Dictionary<string, string?>? settings = null)
    {
        var values = settings ?? [];
        values["Upgrade:BackupConfirmed"] = "true";
        values["Upgrade:ReportPath"] = Path.Combine(_folder, "upgrade-report.md");
        values["Images:Root"] = Images;
        return SetupHost.Create(ConnectionString, values);
    }

    private string Report => File.ReadAllText(Path.Combine(_folder, "upgrade-report.md"));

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

    private Task AddRoomAsync(int id, string nameSql, bool deleted = false) => ExecuteAsync(
        $"SET IDENTITY_INSERT dbo.HotelRooms ON; INSERT dbo.HotelRooms (Id, Name, Occupancy, RegularRate, Details, "
        + $"SqrFt, IsActive, IsBooked, IsDeleted, CreatedDate, UpdatedDate, DeletedDate) VALUES ({id}, {nameSql}, 2, 10, "
        + $"N'd', 20, 1, 0, {(deleted ? 1 : 0)}, SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME()); "
        + "SET IDENTITY_INSERT dbo.HotelRooms OFF;");

    private Task AddImageAsync(int room, string? urlSql) => ExecuteAsync(
        $"INSERT dbo.HotelRoomImages (RoomId, RoomImageUrl) VALUES ({room}, {urlSql ?? "NULL"})");

    [Fact]
    public async Task An_empty_database_gets_the_catalogue_tables_and_no_hotel()
    {
        await using var services = Host();

        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));

        await using var db = Context();
        Assert.Empty(await db.Hotels.ToListAsync(Token));
        Assert.Empty(await db.RoomTypes.ToListAsync(Token));
        Assert.Equal(["bookings", "catalogue", "identity"],
            await db.UpgradeRuns.Select(run => run.Step).OrderBy(step => step).ToListAsync(Token));
        Assert.Contains("Nothing needed attention.", Report);
    }

    [Fact]
    public async Task Awkward_rooms_and_photos_upgrade_without_losing_a_row()
    {
        await MigrateToAsync(BeforeCatalogue);
        var longName = new string('x', 300);
        await AddRoomAsync(1, "N'Dup'");
        await AddRoomAsync(2, "N'  dup  '");
        await AddRoomAsync(3, "N'dup'", deleted: true);
        await AddRoomAsync(4, $"N'{longName}'");
        await AddRoomAsync(5, $"N'{new string('y', 200)}z'");
        await AddRoomAsync(6, $"N'{new string('y', 200)}w'");
        await AddRoomAsync(7, "N'Dup#2'");
        await AddRoomAsync(8, "N'   '");
        await AddRoomAsync(9, "N'Deleted only'", deleted: true);
        var longUrl = "http://h/" + new string('a', 300) + ".png";
        string?[] urls =
        [
            null, "N''", "N'http://h/a.png'", @"N'C:\pics\b.jpg'", "N'http://h/dir/'", @"N'C:\pics\'",
            $"N'{longUrl}'", "N'   '", "N'plain.png'", "N'http://h/mixed\\path/c.png'",
        ];
        foreach (var url in urls)
            await AddImageAsync(1, url);
        await AddImageAsync(9, "N'http://h/z.png'");
        var before = await QueryAsync("SELECT Id, RoomId, RoomImageUrl FROM dbo.HotelRoomImages ORDER BY Id",
            r => (r.GetInt32(0), r.IsDBNull(2) ? null : r.GetString(2)));
        var names = await QueryAsync("SELECT Id, Name FROM dbo.HotelRooms ORDER BY Id", r => r.GetString(1));
        Directory.CreateDirectory(Images);
        await File.WriteAllTextAsync(Path.Combine(Images, "a.png"), "x", Token);
        await using var services = Host();

        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));

        // No row is lost and no value changed: the old column was renamed, not dropped and added.
        Assert.Equal(before, await QueryAsync("SELECT Id, RoomId, LegacyUrl FROM dbo.HotelRoomImages ORDER BY Id",
            r => (r.GetInt32(0), r.IsDBNull(2) ? null : r.GetString(2))));
        Assert.Equal(names, await QueryAsync("SELECT Id, Name FROM dbo.HotelRooms ORDER BY Id", r => r.GetString(1)));
        var rooms = await QueryAsync(
            "SELECT Id, NormalizedName, HotelId, RoomTypeId FROM dbo.HotelRooms ORDER BY Id",
            r => (r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3)));
        Assert.Equal(9, rooms.Count);
        string[] normalized = ["DUP", "DUP#2", "DUP", longName[..200].ToUpperInvariant(), new string('Y', 200),
            new string('Y', 200) + "#6", "DUP#2#7", "", "DELETED ONLY"];
        Assert.Equal(normalized, rooms.Select(room => room.Item2).ToArray());
        Assert.Single(rooms.Select(room => room.Item3).Distinct());
        Assert.Single(rooms.Select(room => room.Item4).Distinct());

        await using var db = Context();
        var hotel = await db.Hotels.SingleAsync(Token);
        Assert.Equal(("Default hotel", "Etc/UTC", 0m, 2, true), (hotel.Name, hotel.TimeZoneId, hotel.TaxPercent,
            hotel.CancellationWindowDays, hotel.IsActive));
        Assert.Equal("Standard", (await db.RoomTypes.SingleAsync(Token)).Name);
        Assert.Equal(rooms[0].Item3, hotel.Id);

        var images = await QueryAsync("SELECT RoomId, FileName, SortOrder FROM dbo.HotelRoomImages ORDER BY Id",
            r => (r.GetInt32(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetInt32(2)));
        string?[] files = [null, null, "a.png", "b.jpg", null, null, null, null, "plain.png", "c.png", "z.png"];
        Assert.Equal(files, images.Select(image => image.Item2).ToArray());
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 0], images.Select(image => image.Item3).ToArray());

        var report = Report;
        Assert.Contains("room 4: " + new string('x', 80) + "...", report);
        Assert.Contains("room 2:   dup   (matched as ...#2)", report);
        Assert.Contains("(matched as ...#2)", report);
        Assert.Contains("room 7: Dup#2 (matched as ...#7)", report);
        Assert.DoesNotContain("room 3", report.Replace("room 3 (deleted)", ""));
        Assert.Contains("Photos without a usable file name", report);
        Assert.Contains("photo 1 of room 1: address empty", report);
        Assert.Contains("photo 2 of room 1: address empty", report);
        Assert.Contains("Photos whose file is not in the images folder", report);
        Assert.Contains("photo 4 of room 1: b.jpg", report);
        Assert.DoesNotContain("a.png", report);
        Assert.Contains("photo 11 of room 9: z.png", report);
    }

    [Fact]
    public async Task The_catalogue_step_applies_the_configured_name_and_zone_once()
    {
        await MigrateToAsync(BeforeCatalogue);
        await AddRoomAsync(1, "N'Only'");
        await using var services = Host(new()
        {
            ["Upgrade:DefaultHotelName"] = "  Grand Plaza ",
            ["Upgrade:DefaultHotelTimeZone"] = "Europe/Paris",
        });

        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));

        await using var db = Context();
        var hotel = await db.Hotels.SingleAsync(Token);
        Assert.Equal(("Grand Plaza", "GRAND PLAZA", "Europe/Paris"), (hotel.Name, hotel.NormalizedName, hotel.TimeZoneId));
    }

    [Fact]
    public async Task An_unknown_default_time_zone_is_reported_and_not_used()
    {
        await MigrateToAsync(BeforeCatalogue);
        await AddRoomAsync(1, "N'Only'");
        await using var services = Host(new() { ["Upgrade:DefaultHotelTimeZone"] = "Mars/Olympus" });

        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));

        await using var db = Context();
        Assert.Equal("Etc/UTC", (await db.Hotels.SingleAsync(Token)).TimeZoneId);
        Assert.Contains("'Mars/Olympus' is not known", Report);
    }

    [Fact]
    public async Task The_demo_seed_adds_two_hotels_with_rooms_and_photos_and_runs_once()
    {
        await using var services = Host(new() { ["Seed:Demo"] = "true" });

        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));

        await using var db = Context();
        var hotels = await db.Hotels.OrderBy(h => h.Id).ToListAsync(Token);
        Assert.Equal(2, hotels.Count);
        Assert.Equal(2, hotels.Select(h => h.TimeZoneId).Distinct().Count());
        Assert.Equal(2, hotels.Select(h => h.TaxPercent).Distinct().Count());
        var rooms = await db.HotelRooms.Include(r => r.RoomType).Include(r => r.RoomAmenities)
            .Include(r => r.HotelRoomImages).ToListAsync(Token);
        Assert.True(rooms.Count >= 3);
        Assert.All(rooms, room =>
        {
            Assert.NotNull(room.RoomType);
            Assert.NotEmpty(room.RoomAmenities);
            Assert.NotEmpty(room.HotelRoomImages);
            Assert.Equal(room.Name.ToUpperInvariant(), room.NormalizedName);
            Assert.All(room.HotelRoomImages, image =>
            {
                Assert.Null(image.LegacyUrl);
                var bytes = File.ReadAllBytes(Path.Combine(Images, image.FileName!));
                Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], bytes[..4]);
            });
        });
        Assert.True(rooms.Select(r => r.HotelId).Distinct().Count() == 2);
        Assert.Equal(["bookings", "catalogue", "demo-reviews", "demo-seed", "identity"],
            await db.UpgradeRuns.Select(run => run.Step).OrderBy(step => step).ToListAsync(Token));
        Assert.Contains("Demo data added: 2 hotels, 4 rooms, 6 photo files", Report);
    }

    [Fact]
    public async Task The_demo_seed_is_not_recorded_when_it_did_not_run_and_runs_when_asked_later()
    {
        await using var off = Host();
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(off));
        await using var db = Context();
        Assert.DoesNotContain("demo-seed", await db.UpgradeRuns.Select(run => run.Step).ToListAsync(Token));
        Assert.False(Directory.Exists(Images));

        await using var on = Host(new() { ["Seed:Demo"] = "true" });
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(on));
        Assert.Equal(2, await db.Hotels.CountAsync(Token));
        Assert.Contains("demo-seed", await db.UpgradeRuns.Select(run => run.Step).ToListAsync(Token));
    }

    [Fact]
    public async Task The_demo_seed_leaves_an_upgraded_installation_alone()
    {
        await MigrateToAsync(BeforeCatalogue);
        await AddRoomAsync(1, "N'Old room'");
        await using var services = Host(new() { ["Seed:Demo"] = "true" });

        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));

        await using var db = Context();
        Assert.Equal("Default hotel", (await db.Hotels.SingleAsync(Token)).Name);
        Assert.Single(await db.HotelRooms.ToListAsync(Token));
        Assert.DoesNotContain("demo-seed", await db.UpgradeRuns.Select(run => run.Step).ToListAsync(Token));
        Assert.False(Directory.Exists(Images));
    }

    [Fact]
    public async Task The_model_rejects_a_room_name_twice_in_one_hotel_but_not_across_hotels_or_when_deleted()
    {
        await using var services = Host(new() { ["Seed:Demo"] = "true" });
        Assert.Equal(SetupExitCode.Success, await SetupHost.RunAsync(services));
        await using var db = Context();
        var room = await db.HotelRooms.AsNoTracking().OrderBy(r => r.Id).FirstAsync(Token);
        var other = await db.Hotels.AsNoTracking().FirstAsync(h => h.Id != room.HotelId, Token);

        HotelRoom Copy(int hotelId, bool deleted = false) => new()
        {
            HotelId = hotelId, RoomTypeId = room.RoomTypeId, Name = room.Name, NormalizedName = room.NormalizedName,
            Details = "d", IsDeleted = deleted,
        };

        db.HotelRooms.AddRange(Copy(other.Id), Copy(room.HotelId, deleted: true));
        await db.SaveChangesAsync(Token);

        db.HotelRooms.Add(Copy(room.HotelId));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Token));
    }
}
