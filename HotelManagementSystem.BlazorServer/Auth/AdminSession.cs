#nullable enable
namespace HotelManagementSystem.BlazorServer.Auth;

/// <summary>Names of the admin sign-in (architecture 4.6).</summary>
public static class AdminSession
{
    public const string Cookie = "hms-admin";
    public const string CookieScheme = "hms-cookie";

    /// <summary>The claim that carries the key of the server-side ticket.</summary>
    public const string SessionClaim = "hms:sid";

    public const string SignInPath = "/auth/signin";
    public const string SignOutPath = "/auth/signout";
    public const string LoginPath = "/login";

    public static string SchemeFor(string providerKey) => "oidc-" + providerKey;

    /// <summary>A path on this site. Anything else becomes the home page.</summary>
    public static string LocalPath(string? returnUrl)
    {
        if (string.IsNullOrEmpty(returnUrl) || returnUrl[0] != '/'
            || (returnUrl.Length > 1 && (returnUrl[1] == '/' || returnUrl[1] == '\\')))
            return "/";

        foreach (var c in returnUrl)
        {
            if (c == '\\' || char.IsControl(c))
                return "/";
        }

        return returnUrl;
    }
}
