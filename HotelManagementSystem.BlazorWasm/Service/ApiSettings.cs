namespace HotelManagementSystem.BlazorWasm.Service;

/// <summary><c>Api:BaseAddress</c>; null when it is missing or unusable, and every call then fails.</summary>
public sealed record ApiSettings(Uri? BaseAddress)
{
    public static ApiSettings FromConfiguration(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return new ApiSettings((Uri?)null);

        // Without the slash a relative request would replace the last segment.
        return new ApiSettings(uri.AbsoluteUri.EndsWith('/') ? uri : new Uri(uri.AbsoluteUri + "/"));
    }
}
