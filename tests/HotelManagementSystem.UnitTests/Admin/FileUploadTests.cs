using HotelManagementSystem.BlazorServer.Data;
using HotelManagementSystem.BlazorServer.Hosting;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.UnitTests.Admin;

public sealed class FileUploadTests : IDisposable
{
    private const string Site = "http://admin.test";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];

    private readonly string _folder = Directory.CreateTempSubdirectory("hms-images-").FullName;
    private readonly string _root;
    private readonly FileUpload _upload;

    public FileUploadTests()
    {
        _root = Path.Combine(_folder, "images");
        _upload = new FileUpload(Options.Create(new ImageOptions { ImageUrl = Site, Root = _root }));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("view.png", ".png")]
    [InlineData("view.JPG", ".jpg")]
    [InlineData("..\\..\\escape.jpeg", ".jpeg")]
    public async Task An_image_is_stored_under_a_random_name_in_the_root(string name, string extension)
    {
        var content = extension == ".png" ? Png : Jpeg;

        var url = await _upload.UploadFile(new BrowserFile(name, content), Token);

        Assert.StartsWith($"{Site}/RoomImages/", url);
        Assert.EndsWith(extension, url);
        var file = Assert.Single(Directory.GetFiles(_folder, "*", SearchOption.AllDirectories));
        Assert.Equal(Path.Combine(_root, url[(url.LastIndexOf('/') + 1)..]), file);
        Assert.Equal(content, await File.ReadAllBytesAsync(file, Token));
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("page.html")]
    [InlineData("noextension")]
    [InlineData("renamed-text.jpg")]
    [InlineData("jpeg-content.png")]
    public async Task Anything_that_is_not_the_image_its_name_says_is_refused(string name)
    {
        var content = name == "jpeg-content.png" ? Jpeg : "just text"u8.ToArray();

        await Assert.ThrowsAsync<ImageRejectedException>(() => _upload.UploadFile(new BrowserFile(name, content), Token));

        Assert.False(Directory.Exists(_root) && Directory.EnumerateFiles(_root).Any());
    }

    [Theory]
    [InlineData(FileUpload.MaxBytes + 1L)]
    [InlineData(10L)] // the browser understates the size
    public async Task An_oversized_image_is_refused(long claimedSize)
    {
        var content = new byte[FileUpload.MaxBytes + 1];
        Png.CopyTo(content, 0);

        var failure = await Record.ExceptionAsync(
            () => _upload.UploadFile(new BrowserFile("big.png", content, claimedSize), Token));

        Assert.NotNull(failure);
        Assert.False(Directory.Exists(_root) && Directory.EnumerateFiles(_root).Any());
    }

    [Fact]
    public async Task A_stored_image_is_deleted_by_its_address()
    {
        var url = await _upload.UploadFile(new BrowserFile("a.png", Png), Token);

        Assert.True(_upload.DeleteFile(url));
        Assert.Empty(Directory.GetFiles(_root));
    }

    [Theory]
    [InlineData(Site + "/RoomImages/../outside.png")]
    [InlineData(Site + "/RoomImages/..\\outside.png")]
    [InlineData(Site + "/RoomImages/sub/outside.png")]
    [InlineData(Site + "/RoomImages/")]
    [InlineData("http://elsewhere.test/RoomImages/outside.png")]
    [InlineData("outside.png")]
    public void An_address_that_leaves_the_folder_deletes_nothing(string url)
    {
        Directory.CreateDirectory(_root);
        var outside = Path.Combine(_folder, "outside.png");
        File.WriteAllBytes(outside, Png);
        File.WriteAllBytes(Path.Combine(_root, "outside.png"), Png);

        Assert.False(_upload.DeleteFile(url));

        Assert.True(File.Exists(outside));
        Assert.True(File.Exists(Path.Combine(_root, "outside.png")));
    }
}
