using System;

namespace Business.Images;

/// <summary>The <c>Images</c> configuration section: <c>Images__Root</c> and <c>Images__PublicBaseUrl</c>.</summary>
public sealed class ImageStoreOptions
{
    public const string Section = "Images";
    public const string DefaultRoot = "/data/images";

    /// <summary>The path under which the API serves the files.</summary>
    public const string RequestPath = "/images";

    /// <summary>The folder of the files. A full path after startup.</summary>
    public string Root { get; set; } = DefaultRoot;

    /// <summary>The address of the API as browsers reach it, for example <c>http://localhost:5101</c>.</summary>
    public string? PublicBaseUrl { get; set; }

    public static bool IsHttpAddress(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
