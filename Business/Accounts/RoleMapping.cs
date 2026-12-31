using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using Common.Contracts.Accounts;

namespace Business.Accounts;

/// <summary>The application roles of a token, from the provider's role claim.</summary>
public static class RoleMapping
{
    private static readonly string[] Known = [AppRoles.Admin, AppRoles.Developer, AppRoles.User];

    /// <summary>
    /// Configured mappings replace the identity mapping, so a provider's own "Admin" value grants nothing once roles are
    /// mapped. No recognised role means <see cref="AppRoles.User"/>.
    /// </summary>
    public static IReadOnlySet<string> Map(ClaimsPrincipal principal, AccountProviderOptions provider)
    {
        var roles = new HashSet<string>(StringComparer.Ordinal);
        foreach (var claim in principal.FindAll(provider.RoleClaim))
        {
            var target = provider.RoleMappings.Count == 0
                ? claim.Value
                : provider.RoleMappings.GetValueOrDefault(claim.Value);
            if (target is not null && Known.Contains(target, StringComparer.Ordinal))
                roles.Add(target);
        }

        if (roles.Count == 0)
            roles.Add(AppRoles.User);

        return roles;
    }
}
