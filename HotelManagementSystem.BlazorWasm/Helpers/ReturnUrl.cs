using Microsoft.AspNetCore.Components;

namespace HotelManagementSystem.BlazorWasm.Helpers;

public static class ReturnUrl
{
    /// <summary>The sign-in address that comes back to the current page.</summary>
    public static string SignIn(NavigationManager navigation)
    {
        var current = "/" + navigation.ToBaseRelativePath(navigation.Uri);
        return $"login?returnUrl={Uri.EscapeDataString(current)}";
    }

    /// <summary>A path on this site. Anything else becomes the home page.
    /// The leading slash stays: without it, "/https://other.example" would turn into an address of another site.</summary>
    public static string Local(string? returnUrl)
    {
        if (string.IsNullOrEmpty(returnUrl) || returnUrl[0] != '/' || returnUrl.StartsWith("//", StringComparison.Ordinal)
            || returnUrl.Any(c => c == '\\' || char.IsControl(c)))
            return "/";

        return returnUrl;
    }
}
