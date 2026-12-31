using System.Security.Claims;
using System.Threading.Tasks;
using Business.Accounts;
using Business.Shared;
using Common.Contracts.Accounts;
using Microsoft.AspNetCore.Components.Authorization;

namespace HotelManagementSystem.BlazorServer.Services;

/// <summary>Who may use the admin site (M5-06).</summary>
public static class AdminAccess
{
    /// <summary>For <c>[Authorize(Roles = ...)]</c>.</summary>
    public const string Roles = AppRoles.Admin + "," + AppRoles.Developer;

    /// <summary>For the pages only an Admin may open: hotels, room types and amenities (requirements section 4).</summary>
    public const string AdminOnly = AppRoles.Admin;

    public static bool IsAdmin(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true && user.IsInRole(AppRoles.Admin);

    public static bool IsAllowed(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true && (user.IsInRole(AppRoles.Admin) || user.IsInRole(AppRoles.Developer));

    /// <summary>
    /// The person acting now, or null if they may not. Actions ask again: the session can end or lose its role while a
    /// page is open.
    /// </summary>
    public static async Task<Actor?> ActorAsync(AuthenticationStateProvider state)
    {
        var user = (await state.GetAuthenticationStateAsync()).User;
        return IsAllowed(user) ? AccountClaims.Read(user).Actor : null;
    }
}
