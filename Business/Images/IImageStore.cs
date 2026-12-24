using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;

namespace Business.Images;

/// <summary>Room photos in the images folder (architecture 7). Save, clean-up and addresses; the rows are the room's.</summary>
public interface IImageStore                   // Admin, Developer
{
    /// <summary>Checks and stores an upload under a random name. A refusal is a result, not an exception.</summary>
    Task<ImageUploadResult> SaveAsync(Actor a, string originalName, long size, Stream content, CancellationToken ct);

    /// <summary>Deletes files that no room refers to and that are older than <paramref name="olderThan"/>.</summary>
    Task DeleteUnusedAsync(TimeSpan olderThan, CancellationToken ct);

    /// <summary>The absolute address of a file, built from <c>Images__PublicBaseUrl</c>.</summary>
    string UrlFor(string fileName);

    // Added to the contract of 5.5: a room save needs both (architecture 7, "removed files are deleted after the save commits").

    /// <summary>True when a safe file name exists in the folder.</summary>
    bool Exists(string fileName);

    /// <summary>Deletes the files, except those a room still refers to. Never throws for a file it cannot delete.</summary>
    Task DeleteIfUnusedAsync(IReadOnlyCollection<string> fileNames, CancellationToken ct);
}
