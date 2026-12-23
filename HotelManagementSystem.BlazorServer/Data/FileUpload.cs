using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HotelManagementSystem.BlazorServer.Hosting;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.BlazorServer.Data;

/// <summary>Room images on disk. The stored name is random; the name the browser sent only supplies the extension.</summary>
public sealed class FileUpload(IOptions<ImageOptions> options) : IFileUpload
{
    public const int MaxBytes = 5 * 1024 * 1024;

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly ImageOptions _images = options.Value;

    public async Task<string> UploadFile(IBrowserFile file, CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(file.Name).ToLowerInvariant();
        var signature = SignatureFor(extension)
            ?? throw new ImageRejectedException("Only .jpg, .jpeg and .png files can be uploaded.");
        if (file.Size > MaxBytes)
            throw TooLarge();

        using var content = new MemoryStream();
        // The stream refuses to hand over more than the limit, whatever size the browser claimed.
        try
        {
            await using var source = file.OpenReadStream(MaxBytes, cancellationToken);
            await source.CopyToAsync(content, cancellationToken);
        }
        catch (IOException) when (content.Length > MaxBytes)
        {
            throw TooLarge();
        }

        if (content.Length > MaxBytes)
            throw TooLarge();
        if (!content.GetBuffer().AsSpan(0, (int)content.Length).StartsWith(signature))
            throw new ImageRejectedException("The file is not a JPEG or PNG image that matches its extension.");

        var name = $"{Guid.NewGuid():N}{extension}";
        Directory.CreateDirectory(_images.Root);
        var path = Path.Combine(_images.Root, name);
        try
        {
            await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            content.Position = 0;
            await content.CopyToAsync(target, cancellationToken);
        }
        catch
        {
            File.Delete(path);
            throw;
        }

        return $"{_images.ImageUrl?.TrimEnd('/')}{ImageOptions.RequestPath}/{name}";
    }

    public bool DeleteFile(string imageUrl)
    {
        if (PathOf(imageUrl) is not { } path || !File.Exists(path))
            return false;

        File.Delete(path);
        return true;
    }

    /// <summary>The file of one of our image addresses, or null for anything that could point elsewhere.</summary>
    private string? PathOf(string imageUrl)
    {
        var prefix = $"{_images.ImageUrl?.TrimEnd('/')}{ImageOptions.RequestPath}/";
        if (!imageUrl.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return null;

        var name = imageUrl[prefix.Length..];
        // Both separators are checked: Linux does not treat a backslash as one, Windows does.
        if (name.Length == 0 || name.IndexOfAny(['/', '\\', ':']) >= 0 || name.Contains("..")
            || SignatureFor(Path.GetExtension(name).ToLowerInvariant()) is null)
            return null;

        return Path.Combine(_images.Root, name);
    }

    private static byte[]? SignatureFor(string extension) => extension switch
    {
        ".jpg" or ".jpeg" => Jpeg,
        ".png" => Png,
        _ => null,
    };

    private static ImageRejectedException TooLarge() => new("The file is larger than 5 MB.");
}
