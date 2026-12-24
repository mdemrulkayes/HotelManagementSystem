using System;
using System.IO;
using System.Linq;

namespace Business.Images;

/// <summary>What a stored file name may look like. A name from a browser or a room is never used in a path before this passes.</summary>
internal static class ImageNames
{
    public static readonly string[] Extensions = [".jpg", ".jpeg", ".png"];

    public static bool IsSafe(string? fileName) =>
        !string.IsNullOrEmpty(fileName)
        && fileName.Length <= DataAccess.Data.HotelRoomImage.FileNameMaxLength
        && fileName == fileName.Trim()
        && fileName.IndexOfAny(['/', '\\', ':', '\0', '*', '?', '"', '<', '>', '|']) < 0
        && !fileName.Contains("..", StringComparison.Ordinal)
        && !fileName.Any(char.IsControl)
        && Array.IndexOf(Extensions, Path.GetExtension(fileName).ToLowerInvariant()) >= 0;
}
