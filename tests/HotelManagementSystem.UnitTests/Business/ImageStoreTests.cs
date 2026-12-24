using Business.Images;
using Business.Shared;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.UnitTests.Business;

public sealed class ImageStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "hms-store-" + Guid.NewGuid().ToString("N"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    private ImageStore Store(string baseUrl = "http://img.example.test:5101", IDbContextFactory<CoreDbContext>? contexts = null,
        TimeProvider? time = null) =>
        new(contexts!, Options.Create(new ImageStoreOptions { Root = _root, PublicBaseUrl = baseUrl }),
            time ?? TimeProvider.System, NullLogger<ImageStore>.Instance);

    private Task<ImageUploadResult> SaveAsync(string name, byte[] content, long? size = null, ImageStore? store = null,
        Actor? actor = null) =>
        (store ?? Store()).SaveAsync(actor ?? CatalogData.Admin, name, size ?? content.Length,
            new MemoryStream(content), Token);

    private static byte[] Padded(byte[] head, int length)
    {
        var bytes = new byte[length];
        head.CopyTo(bytes, 0);
        return bytes;
    }

    [Theory]
    [InlineData("room.png", "png")]
    [InlineData("ROOM.PNG", "png")]
    [InlineData("room.jpg", "jpg")]
    [InlineData("room.jpeg", "jpeg")]
    [InlineData("a.b.JPG", "jpg")]
    public async Task A_valid_image_is_stored_under_a_random_name_with_its_extension(string original, string extension)
    {
        var content = extension == "png" ? CatalogData.Images.Png : CatalogData.Images.Jpeg;

        var result = await SaveAsync(original, content);

        Assert.Null(result.Error);
        var image = result.Image!;
        Assert.Matches($@"^[0-9a-f]{{32}}\.{extension}$", image.FileName);
        Assert.Equal($"http://img.example.test:5101/images/{image.FileName}", image.Url);
        Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(_root, image.FileName), Token));
    }

    [Fact]
    public async Task The_original_name_never_reaches_the_path()
    {
        var result = await SaveAsync("..\\..\\evil/../x.png", CatalogData.Images.Png);

        var name = result.Image!.FileName;
        Assert.DoesNotContain("evil", name);
        Assert.Single(Directory.GetFiles(_root));
    }

    [Theory]
    [InlineData("room.gif")]
    [InlineData("room.txt")]
    [InlineData("room")]
    [InlineData("")]
    [InlineData("room.png.exe")]
    public async Task Another_type_is_refused(string name)
    {
        var result = await SaveAsync(name, CatalogData.Images.Png);

        Assert.Equal(ImageError.WrongType, result.Error);
        Assert.Null(result.Image);
        Assert.False(Directory.Exists(_root) && Directory.GetFiles(_root).Length > 0);
    }

    [Fact]
    public async Task A_file_that_is_not_the_image_its_extension_claims_is_refused()
    {
        Assert.Equal(ImageError.NotAnImage, (await SaveAsync("a.png", CatalogData.Images.Jpeg)).Error);
        Assert.Equal(ImageError.NotAnImage, (await SaveAsync("a.jpg", CatalogData.Images.Png)).Error);
        Assert.Equal(ImageError.NotAnImage, (await SaveAsync("a.png", "<html>hi</html>"u8.ToArray())).Error);
        Assert.Equal(ImageError.NotAnImage, (await SaveAsync("a.png", [])).Error);
        Assert.False(Directory.Exists(_root) && Directory.GetFiles(_root).Length > 0);
    }

    [Fact]
    public async Task Five_megabytes_are_kept_and_one_byte_more_is_refused_whatever_size_was_claimed()
    {
        var limit = ImageStore.MaxBytes;
        Assert.Null((await SaveAsync("a.png", Padded(CatalogData.Images.Png, limit))).Error);

        var over = Padded(CatalogData.Images.Png, limit + 1);
        Assert.Equal(ImageError.TooLarge, (await SaveAsync("a.png", over)).Error);
        // The size the browser claims is not trusted.
        Assert.Equal(ImageError.TooLarge, (await SaveAsync("a.png", over, size: 10)).Error);
        Assert.Equal(ImageError.TooLarge, (await SaveAsync("a.png", CatalogData.Images.Png, size: limit + 1)).Error);
        Assert.Single(Directory.GetFiles(_root));
    }

    [Fact]
    public async Task A_guest_cannot_upload()
    {
        var failure = await Assert.ThrowsAsync<AppException>(
            () => SaveAsync("a.png", CatalogData.Images.Png, actor: CatalogData.Guest));

        Assert.Equal(ErrorCodes.Forbidden, failure.Code);
    }

    [Fact]
    public void An_address_is_built_from_the_public_base_with_or_without_a_trailing_slash_and_names_are_escaped()
    {
        Assert.Equal("http://x.test:5101/images/a.png", Store("http://x.test:5101/").UrlFor("a.png"));
        Assert.Equal("http://x.test:5101/images/a.png", Store("http://x.test:5101").UrlFor("a.png"));
        Assert.Equal("http://x.test/images/my%20room%231.png", Store("http://x.test").UrlFor("my room#1.png"));
    }

    [Theory]
    [InlineData("a.png", true)]
    [InlineData("a b.JPG", true)]
    [InlineData("../a.png", false)]
    [InlineData("..\\a.png", false)]
    [InlineData("sub/a.png", false)]
    [InlineData("C:a.png", false)]
    [InlineData("a..png", false)]
    [InlineData("a.txt", false)]
    [InlineData("", false)]
    [InlineData(" a.png", false)]
    public void A_name_exists_only_when_it_is_safe_and_the_file_is_there(string name, bool safe)
    {
        Directory.CreateDirectory(_root);
        // The safe names exist; unsafe names are refused before the disk is asked, so no file is needed for them.
        if (safe)
            File.WriteAllBytes(Path.Combine(_root, name), CatalogData.Images.Png);
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(_root)!, "a.png"), CatalogData.Images.Png);
        try
        {
            Assert.Equal(safe, Store().Exists(name));
        }
        finally
        {
            File.Delete(Path.Combine(Path.GetDirectoryName(_root)!, "a.png"));
        }

        Assert.False(Store().Exists("missing.png"));
    }

    [Fact]
    public async Task Unused_files_older_than_the_limit_are_deleted_and_the_rest_kept()
    {
        await using var database = await SqlDatabase.CreateAsync();
        var now = new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
        var store = Store(contexts: database.Factory(), time: new ControlledTime(now));
        Directory.CreateDirectory(_root);
        string Write(string name, TimeSpan age)
        {
            var path = Path.Combine(_root, name);
            File.WriteAllBytes(path, CatalogData.Images.Png);
            File.SetLastWriteTimeUtc(path, (now - age).UtcDateTime);
            return path;
        }

        var oldUnused = Write("old-unused.png", TimeSpan.FromHours(25));
        var oldUsed = Write("old-used.png", TimeSpan.FromHours(30));
        var young = Write("young.png", TimeSpan.FromHours(2));
        var other = Write("notes.txt", TimeSpan.FromDays(9));
        var hotel = await CatalogData.HotelAsync(database);
        await CatalogData.RoomAsync(database, hotel, await CatalogData.TypeAsync(database), files: ["old-used.png"]);

        await store.DeleteUnusedAsync(TimeSpan.FromHours(24), Token);

        Assert.False(File.Exists(oldUnused));
        Assert.True(File.Exists(oldUsed));
        Assert.True(File.Exists(young));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public async Task Clean_up_with_no_folder_does_nothing()
    {
        await using var database = await SqlDatabase.CreateAsync();

        await Store(contexts: database.Factory()).DeleteUnusedAsync(TimeSpan.Zero, Token);

        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public async Task Named_files_are_deleted_unless_a_room_uses_them_and_unsafe_names_are_ignored()
    {
        await using var database = await SqlDatabase.CreateAsync();
        var store = Store(contexts: database.Factory());
        Directory.CreateDirectory(_root);
        foreach (var name in new[] { "free.png", "used.png" })
            File.WriteAllBytes(Path.Combine(_root, name), CatalogData.Images.Png);
        var outside = Path.Combine(Path.GetDirectoryName(_root)!, "outside-" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(outside, CatalogData.Images.Png);
        var hotel = await CatalogData.HotelAsync(database);
        await CatalogData.RoomAsync(database, hotel, await CatalogData.TypeAsync(database), files: ["used.png"]);

        try
        {
            await store.DeleteIfUnusedAsync(["free.png", "used.png", "missing.png", "../" + Path.GetFileName(outside)], Token);

            Assert.False(File.Exists(Path.Combine(_root, "free.png")));
            Assert.True(File.Exists(Path.Combine(_root, "used.png")));
            Assert.True(File.Exists(outside));
        }
        finally
        {
            File.Delete(outside);
        }
    }
}
