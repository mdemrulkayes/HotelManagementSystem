using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Rooms;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Business.Images;

public sealed class ImageStore(IDbContextFactory<CoreDbContext> contexts, IOptions<ImageStoreOptions> options,
    TimeProvider time, ILogger<ImageStore> logger) : IImageStore
{
    public const int MaxBytes = 5 * 1024 * 1024;

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private string Root => options.Value.Root;

    public async Task<ImageUploadResult> SaveAsync(Actor a, string originalName, long size, Stream content,
        CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin, AppRoles.Developer);

        // The name from the browser supplies the extension only.
        var extension = Path.GetExtension(originalName ?? "").ToLowerInvariant();
        var signature = extension switch
        {
            ".jpg" or ".jpeg" => Jpeg,
            ".png" => Png,
            _ => null,
        };
        if (signature is null)
            return Refused(ImageError.WrongType);
        if (size > MaxBytes)
            return Refused(ImageError.TooLarge);

        // Read at most one byte more than allowed, whatever size the caller claimed.
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxBytes)
                return Refused(ImageError.TooLarge);
        }

        if (!buffer.GetBuffer().AsSpan(0, (int)buffer.Length).StartsWith(signature))
            return Refused(ImageError.NotAnImage);

        var name = $"{Guid.NewGuid():N}{extension}";
        Directory.CreateDirectory(Root);
        var path = Path.Combine(Root, name);
        try
        {
            await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            buffer.Position = 0;
            await buffer.CopyToAsync(target, ct);
        }
        catch
        {
            TryDelete(path);
            throw;
        }

        return new ImageUploadResult(new RoomImage(name, UrlFor(name)), null);
    }

    public string UrlFor(string fileName) =>
        $"{options.Value.PublicBaseUrl?.TrimEnd('/')}{ImageStoreOptions.RequestPath}/{Uri.EscapeDataString(fileName)}";

    public bool Exists(string fileName) => ImageNames.IsSafe(fileName) && File.Exists(Path.Combine(Root, fileName));

    public async Task DeleteUnusedAsync(TimeSpan olderThan, CancellationToken ct)
    {
        if (!Directory.Exists(Root))
            return;

        // Files first, rows after: a file saved to a room in between is found referenced.
        var cutoff = time.GetUtcNow().UtcDateTime - olderThan;
        var old = Directory.EnumerateFiles(Root)
            .Select(path => (Path: path, Name: Path.GetFileName(path)))
            .Where(f => ImageNames.IsSafe(f.Name) && File.GetLastWriteTimeUtc(f.Path) < cutoff)
            .ToList();
        if (old.Count == 0)
            return;

        await using var db = await contexts.CreateDbContextAsync(ct);
        var used = (await db.HotelRoomImages.Where(i => i.FileName != null).Select(i => i.FileName!).Distinct()
            .ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in old.Where(f => !used.Contains(f.Name)))
            TryDelete(file.Path);
    }

    public async Task DeleteIfUnusedAsync(IReadOnlyCollection<string> fileNames, CancellationToken ct)
    {
        var names = fileNames.Where(ImageNames.IsSafe).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0)
            return;

        await using var db = await contexts.CreateDbContextAsync(ct);
        var used = await db.HotelRoomImages.Where(i => i.FileName != null && names.Contains(i.FileName))
            .Select(i => i.FileName!).ToListAsync(ct);
        foreach (var name in names.Except(used, StringComparer.OrdinalIgnoreCase))
            TryDelete(Path.Combine(Root, name));
    }

    private static ImageUploadResult Refused(ImageError error) => new(null, error);

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover file is cleaned up with the next run; it must never fail the work that led here.
            logger.LogWarning(exception, "An image file could not be deleted");
        }
    }
}
