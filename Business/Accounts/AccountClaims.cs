using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;

namespace Business.Accounts;

/// <summary>
/// How an <see cref="AccountResolution"/> travels on the signed-in principal. The authentication setup of a host calls
/// <see cref="Apply"/> after the token is validated; endpoints and pages call <see cref="Read"/>.
/// </summary>
public static class AccountClaims
{
    private const string Prefix = "hms:";

    public const string UserId = "hms:uid";
    public const string Link = "hms:link";
    public const string Provider = "hms:provider";
    public const string Name = "hms:name";
    public const string Email = "hms:email";

    /// <summary>The only role claim type the returned principal honours, so a role in the token itself grants nothing.</summary>
    public const string Role = "hms:role";

    public static ClaimsPrincipal Apply(ClaimsPrincipal principal, AccountResolution account)
    {
        // A token must not be able to bring its own hms: claims.
        var claims = principal.Claims.Where(c => !c.Type.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            .ToList();
        claims.Add(new Claim(Provider, account.ProviderKey));
        claims.Add(new Claim(Link, account.LinkStatus.ToString()));
        if (account.Name is not null)
            claims.Add(new Claim(Name, account.Name));
        if (account.Email is not null)
            claims.Add(new Claim(Email, account.Email));
        if (account.Actor is { } actor)
        {
            claims.Add(new Claim(UserId, actor.UserId));
            claims.AddRange(actor.Roles.Select(role => new Claim(Role, role)));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims,
            principal.Identity?.AuthenticationType ?? "hms", Name, Role));
    }

    public static AccountResolution Read(ClaimsPrincipal principal)
    {
        var provider = principal.FindFirst(Provider)?.Value;
        if (provider is null || !Enum.TryParse<LinkStatus>(principal.FindFirst(Link)?.Value, out var status))
            throw new AppException(ErrorCodes.Unauthenticated, "Sign in to continue.");

        var name = principal.FindFirst(Name)?.Value;
        var email = principal.FindFirst(Email)?.Value;
        var userId = principal.FindFirst(UserId)?.Value;
        var actor = status == LinkStatus.Ok && userId is not null
            ? new Actor(userId, name ?? email ?? "",
                principal.FindAll(Role).Select(c => c.Value).ToHashSet(StringComparer.Ordinal))
            : null;

        return new AccountResolution(provider, status, actor, name, email);
    }

    /// <summary>The linked account of the caller, or <see cref="ErrorCodes.AccountNotLinked"/>.</summary>
    public static Actor RequireActor(ClaimsPrincipal principal) => RequireActor(Read(principal));

    public static Actor RequireActor(AccountResolution account) => account.Actor
        ?? throw new AppException(ErrorCodes.AccountNotLinked, "Your sign-in is not linked to an account.");
}
