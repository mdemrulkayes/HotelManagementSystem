using System;
using System.IO;
using Microsoft.Extensions.Configuration;

namespace DataAccess.Setup;

/// <summary>The images folder of the setup run (<c>Images__Root</c>, architecture 7).</summary>
internal static class ImageFolder
{
    public const string RootKey = "Images:Root";
    public const string DefaultRoot = "/data/images";

    public static string Root(IConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configuration[RootKey]) ? DefaultRoot : configuration[RootKey]!;

    /// <summary>True when the file is in the folder. A name the file system rejects counts as missing.</summary>
    public static bool Contains(string root, string fileName)
    {
        try
        {
            return File.Exists(Path.Combine(root, fileName));
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }
}
