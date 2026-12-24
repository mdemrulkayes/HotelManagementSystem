namespace HotelManagementSystem.IntegrationTests.Infrastructure;

/// <summary>
/// A database made by the real <c>--setup</c> and filled with a small hotel catalogue by plain SQL, the API on it,
/// and a throwaway images folder with real files. Names start with "Qa " so tests can tell them apart.
/// </summary>
public sealed class CatalogueApi(SqlServerFixture server) : IAsyncLifetime
{
    /// <summary>A valid 1x1 PNG.</summary>
    public static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    /// <summary>The start of a JPEG file; the server serves bytes and never decodes them.</summary>
    public static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0xFF, 0xD9];

    public const int ManyRooms = 55;

    public string ConnectionString { get; } = server.NewDatabase("HmsCatalogue");

    public string ImagesRoot { get; } = Directory.CreateTempSubdirectory("hms-images-").FullName;

    /// <summary>A file one level above the images folder, which no request may ever reach.</summary>
    public string OutsideFile => Path.Combine(Path.GetDirectoryName(ImagesRoot)!, "hms-outside-secret.txt");

    private string OutsideImage => Path.Combine(Path.GetDirectoryName(ImagesRoot)!, "hms-outside-secret.png");

    internal ApiFactory Api { get; private set; } = null!;

    public int HarbourHotel { get; private set; }
    public int DormantHotel { get; private set; }
    public int CrowdHotel { get; private set; }
    public int SuiteType { get; private set; }
    public int SingleType { get; private set; }
    public int Wifi { get; private set; }
    public int Pool { get; private set; }
    public int Gym { get; private set; }

    /// <summary>Alpha: suite, 200, 4 guests, Wi-Fi + Pool, two photos. Beta: single, 80, 1 guest, Wi-Fi, no photo. Gamma: single, 120, 2 guests, all three.</summary>
    public int Alpha { get; private set; }
    public int Beta { get; private set; }
    public int Gamma { get; private set; }
    public int Switched { get; private set; }
    public int Removed { get; private set; }
    public int InDormantHotel { get; private set; }

    public async ValueTask InitializeAsync()
    {
        var setup = await ApiProcess.SetupAsync(ConnectionString);
        Assert.True(setup.ExitCode == 0, setup.Output);

        HarbourHotel = await HotelAsync("Qa Harbour", active: true, tax: 10m);
        DormantHotel = await HotelAsync("Qa Dormant", active: false, tax: 5m);
        CrowdHotel = await HotelAsync("Qa Crowd", active: true, tax: 0m);
        SuiteType = await LookupAsync("RoomTypes", "Qa Suite");
        SingleType = await LookupAsync("RoomTypes", "Qa Single");
        Wifi = await LookupAsync("Amenities", "Qa Wifi");
        Pool = await LookupAsync("Amenities", "Qa Pool");
        Gym = await LookupAsync("Amenities", "Qa Gym");

        Alpha = await RoomAsync(HarbourHotel, "Qa Alpha", SuiteType, 4, 200m, [Wifi, Pool], ["a-first.png", "b-second.jpg"]);
        Beta = await RoomAsync(HarbourHotel, "Qa Beta", SingleType, 1, 80m, [Wifi], []);
        Gamma = await RoomAsync(HarbourHotel, "Qa Gamma", SingleType, 2, 120m, [Wifi, Pool, Gym], ["c-third.png"]);
        Switched = await RoomAsync(HarbourHotel, "Qa Switched off", SingleType, 2, 50m, [Wifi], ["c-third.png"], active: false);
        Removed = await RoomAsync(HarbourHotel, "Qa Removed", SingleType, 2, 60m, [Wifi], ["c-third.png"], deleted: true);
        InDormantHotel = await RoomAsync(DormantHotel, "Qa Hidden by hotel", SingleType, 2, 70m, [Wifi], ["c-third.png"]);
        await Database.ExecuteAsync(ConnectionString, """
            DECLARE @i int = 1;
            WHILE @i <= @count
            BEGIN
                INSERT INTO HotelRooms (Name, NormalizedName, Occupancy, RegularRate, Details, SqrFt, IsActive, IsBooked,
                    IsDeleted, CreatedDate, UpdatedDate, DeletedDate, HotelId, RoomTypeId)
                VALUES (CONCAT(N'Qa Crowd ', RIGHT(CONCAT('000', @i), 3)), CONCAT(N'QA CROWD ', RIGHT(CONCAT('000', @i), 3)),
                    2, 300 + @i, N'Crowd', 100, 1, 0, 0, SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME(), @hotel, @type);
                SET @i += 1;
            END
            """, ("@count", ManyRooms), ("@hotel", CrowdHotel), ("@type", SingleType));

        await File.WriteAllBytesAsync(Path.Combine(ImagesRoot, "a-first.png"), Png);
        await File.WriteAllBytesAsync(Path.Combine(ImagesRoot, "b-second.jpg"), Jpeg);
        await File.WriteAllBytesAsync(Path.Combine(ImagesRoot, "c-third.png"), Png);
        await File.WriteAllTextAsync(Path.Combine(ImagesRoot, "note.txt"), "text, not an image");
        await File.WriteAllTextAsync(Path.Combine(ImagesRoot, "page.html"), "<script>alert(1)</script>");
        await File.WriteAllTextAsync(Path.Combine(ImagesRoot, "vector.svg"), "<svg xmlns='http://www.w3.org/2000/svg'/>");
        Directory.CreateDirectory(Path.Combine(ImagesRoot, "nested"));
        await File.WriteAllBytesAsync(Path.Combine(ImagesRoot, "nested", "inner.png"), Png);
        await File.WriteAllTextAsync(OutsideFile, "outside-secret-value");
        await File.WriteAllBytesAsync(OutsideImage, CatalogueApi.Png);

        Api = new ApiFactory(ConnectionString, settings: new Dictionary<string, string> { ["Images:Root"] = ImagesRoot });
    }

    public async ValueTask DisposeAsync()
    {
        if (Api is not null)
            await Api.DisposeAsync();
        Directory.Delete(ImagesRoot, recursive: true);
        File.Delete(OutsideFile);
        File.Delete(OutsideImage);
    }

    private Task<int> HotelAsync(string name, bool active, decimal tax) => Database.ScalarAsync<int>(ConnectionString, """
        INSERT INTO Hotels (Name, NormalizedName, Address, TimeZoneId, TaxPercent, CancellationWindowDays, IsActive)
        OUTPUT INSERTED.Id VALUES (@n, UPPER(@n), N'1 Quay Road', N'Etc/UTC', @tax, 2, @active)
        """, ("@n", name), ("@tax", tax), ("@active", active));

    private Task<int> LookupAsync(string table, string name) => Database.ScalarAsync<int>(ConnectionString,
        $"INSERT INTO {table} (Name, NormalizedName) OUTPUT INSERTED.Id VALUES (@n, UPPER(@n))", ("@n", name));

    private async Task<int> RoomAsync(int hotel, string name, int type, int occupancy, decimal rate, int[] amenities,
        string[] images, bool active = true, bool deleted = false)
    {
        var id = await Database.ScalarAsync<int>(ConnectionString, """
            INSERT INTO HotelRooms (Name, NormalizedName, Occupancy, RegularRate, Details, SqrFt, IsActive, IsBooked,
                IsDeleted, CreatedDate, UpdatedDate, DeletedDate, HotelId, RoomTypeId)
            OUTPUT INSERTED.Id
            VALUES (@n, UPPER(@n), @occ, @rate, N'Details of ' + @n, 250.5, @active, 0, @deleted, SYSUTCDATETIME(),
                SYSUTCDATETIME(), SYSUTCDATETIME(), @hotel, @type)
            """, ("@n", name), ("@occ", occupancy), ("@rate", rate), ("@active", active), ("@deleted", deleted),
            ("@hotel", hotel), ("@type", type));
        foreach (var amenity in amenities)
            await Database.ExecuteAsync(ConnectionString,
                "INSERT INTO RoomAmenities (RoomId, AmenityId) VALUES (@r, @a)", ("@r", id), ("@a", amenity));
        // Photos are stored in reverse of their file name order on purpose: SortOrder, not insertion, decides.
        var order = images.Length;
        foreach (var file in images)
            await Database.ExecuteAsync(ConnectionString,
                "INSERT INTO HotelRoomImages (RoomId, FileName, SortOrder) VALUES (@r, @f, @o)",
                ("@r", id), ("@f", file), ("@o", order--));
        return id;
    }
}
