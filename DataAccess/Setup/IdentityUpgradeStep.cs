using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace DataAccess.Setup;

/// <summary>
/// DM-5: old roles grant nothing now, so the report lists the accounts that held Admin or Developer and the owner
/// grants roles in the identity provider. It only reads; accounts and role rows stay as they are.
/// </summary>
internal sealed class IdentityUpgradeStep : IUpgradeStep
{
    public string Name => "identity";

    public async Task<string?> RunAsync(CoreDbContext db, CancellationToken cancellationToken)
    {
        var rows = await (
                from user in db.Users
                join held in db.UserRoles on user.Id equals held.UserId
                join role in db.Roles on held.RoleId equals role.Id
                where role.NormalizedName == "ADMIN" || role.NormalizedName == "DEVELOPER"
                select new
                {
                    user.Id,
                    user.Email,
                    user.UserName,
                    user.EmailConfirmed,
                    user.IsDeleted,
                    Role = role.Name,
                })
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
            return "No account held the old Admin or Developer role.";

        var text = new StringBuilder(
            "These accounts held the old Admin or Developer role, which grants nothing now. Give the role in the "
            + "identity provider to the people who should keep it. Check each one first: the old application let "
            + "people register themselves.\n\n");
        foreach (var account in rows.GroupBy(row => row.Id)
                     .Select(group => (User: group.First(), Roles: group.Select(row => row.Role).Order()))
                     .OrderBy(account => account.User.Email, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(account => account.User.Id, StringComparer.Ordinal))
        {
            var user = account.User;
            text.Append("- ").Append(OneLine(user.Email ?? user.UserName ?? user.Id))
                .Append(": ").Append(string.Join(", ", account.Roles));
            if (!user.EmailConfirmed)
                text.Append(" (email not confirmed)");
            if (user.IsDeleted)
                text.Append(" (deleted account)");
            text.Append('\n');
        }

        return text.ToString();
    }

    /// <summary>Old values were typed by users; a line break must not forge a line of the report.</summary>
    private static string OneLine(string value) =>
        new(value.Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c).ToArray());
}
