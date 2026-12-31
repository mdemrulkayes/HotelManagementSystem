#nullable enable
using System.Security.Claims;
using System.Threading.Tasks;
using Business.Accounts;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.BlazorServer.Auth;

/// <summary>
/// Decides whether a sign-in may continue the session that the browser already has. The same person keeps it, so that
/// other tabs stay signed in. For anyone else it ends first, and the cookie handler then stores a new one under a new
/// key: a key planted in or left behind in the browser never leads to the session of the next person.
/// </summary>
public static class SignInSession
{
    // The cookie handler's own claim in the browser's cookie, naming the stored ticket.
    private const string KeyClaim = "Microsoft.AspNetCore.Authentication.Cookies-SessionId";

    /// <summary>Must run before the cookie handler reads the request's cookie, which it does once per request.</summary>
    public static async Task EndOtherPersonsAsync(HttpContext context, ClaimsPrincipal? next)
    {
        var options = context.RequestServices.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(AdminSession.CookieScheme);
        var cookie = options.CookieManager.GetRequestCookie(context, options.Cookie.Name!);
        if (string.IsNullOrEmpty(cookie)
            || options.TicketDataFormat.Unprotect(cookie)?.Principal.FindFirst(KeyClaim)?.Value is not { } key)
            return;

        var current = await options.SessionStore!.RetrieveAsync(key);
        if (current is not null && !SamePerson(current.Principal, next))
            await options.SessionStore.RemoveAsync(key);
    }

    /// <summary>The same subject at the same provider. Unknown is never the same.</summary>
    public static bool SamePerson(ClaimsPrincipal? one, ClaimsPrincipal? other) =>
        Same(one, other, "sub") && Same(one, other, AccountClaims.Provider);

    private static bool Same(ClaimsPrincipal? one, ClaimsPrincipal? other, string claim) =>
        one?.FindFirst(claim)?.Value is { Length: > 0 } value
        && string.Equals(value, other?.FindFirst(claim)?.Value, System.StringComparison.Ordinal);
}
