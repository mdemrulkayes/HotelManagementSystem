using System;

namespace HotelManagementSystem.BlazorServer.Hosting;

public sealed class ApiClientOptions
{
    public const string Section = "Api";

    /// <summary>Address of the API including <c>/api/</c>, used by the account pages until slice 2.</summary>
    public string BaseAddress { get; set; } = "";

    public static bool IsHttpAddress(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    public Uri ToUri() => new(BaseAddress.EndsWith('/') ? BaseAddress : BaseAddress + "/");
}

public sealed class ImageOptions
{
    /// <summary>Path under which this site serves the room images.</summary>
    public const string RequestPath = "/RoomImages";

    /// <summary>Address of this site, the start of the stored image addresses.</summary>
    public string? ImageUrl { get; set; }

    /// <summary>Folder of the image files, from <c>Images:Root</c>. A full path after startup.</summary>
    public string Root { get; set; } = "";
}
