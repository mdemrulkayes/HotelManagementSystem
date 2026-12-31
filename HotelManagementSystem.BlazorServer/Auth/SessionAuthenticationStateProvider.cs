#nullable enable
using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Business.Accounts;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.BlazorServer.Auth;

/// <summary>
/// Checks the session of a circuit every minute. A refused renewal leaves the circuit without an identity; new roles
/// are published to it.
/// </summary>
public sealed class SessionAuthenticationStateProvider(ILoggerFactory loggers, SessionRefresher refresher)
    : RevalidatingServerAuthenticationStateProvider(loggers)
{
    protected override TimeSpan RevalidationInterval => TimeSpan.FromMinutes(1);

    protected override Task<bool> ValidateAuthenticationStateAsync(AuthenticationState authenticationState,
        CancellationToken cancellationToken) => ValidateAsync(authenticationState.User, cancellationToken);

    public async Task<bool> ValidateAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if (user.Identity?.IsAuthenticated != true)
            return true;

        var key = user.FindFirst(AdminSession.SessionClaim)?.Value;
        if (key is null)
            return false;

        var check = await refresher.EnsureFreshAsync(key, cancellationToken);
        if (check.Status != SessionStatus.Valid || check.Principal is null)
            return false;

        if (Access(user) != Access(check.Principal))
            SetAuthenticationState(Task.FromResult(new AuthenticationState(check.Principal)));

        return true;
    }

    private static string Access(ClaimsPrincipal principal) => string.Join(',', principal.Claims
        .Where(c => c.Type is AccountClaims.Role or AccountClaims.Link or AccountClaims.UserId)
        .Select(c => c.Type + "=" + c.Value)
        .Order(StringComparer.Ordinal));
}
