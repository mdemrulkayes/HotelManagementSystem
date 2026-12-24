using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Business.Accounts;

/// <summary>Accounts and their links to provider identities (architecture 4.5).</summary>
public sealed partial class AccountService(
    IDbContextFactory<CoreDbContext> contexts,
    IOptions<AccountOptions> options,
    ILogger<AccountService> logger) : IAccountService
{
    // Column limits: both login keys, and email and user name of an account.
    private const int SubjectMaxLength = 450;
    private const int TextMaxLength = 256;
    private const int Attempts = 3;

    public async Task<AccountResolution> ResolveAsync(string providerKey, ClaimsPrincipal principal,
        CancellationToken ct)
    {
        var identity = ReadIdentity(providerKey, principal);

        // Parallel first requests of one person are settled by the database: the loser's save fails as a whole and
        // the next attempt finds what the winner stored.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await ResolveOnceAsync(identity, ct);
            }
            catch (DbUpdateException) when (attempt < Attempts)
            {
                logger.LogInformation("Sign-in of {Provider} changed concurrently; evaluating it again", providerKey);
            }
        }
    }

    public async Task<Me> GetAsync(AccountResolution account, CancellationToken ct)
    {
        var provider = options.Value.Providers.GetValueOrDefault(account.ProviderKey);
        string? phone = null;
        if (account.Actor is { } actor)
        {
            await using var db = await contexts.CreateDbContextAsync(ct);
            phone = await db.Users.Where(u => u.Id == actor.UserId).Select(u => u.PhoneNumber)
                .SingleOrDefaultAsync(ct);
        }

        return new Me(account.Name, account.Email, phone,
            account.Actor?.Roles.Order(StringComparer.Ordinal).ToList() ?? [],
            account.LinkStatus, account.ProviderKey,
            string.IsNullOrWhiteSpace(provider?.DisplayName) ? account.ProviderKey : provider.DisplayName,
            string.IsNullOrWhiteSpace(provider?.AccountUrl) ? null : provider.AccountUrl);
    }

    public async Task<Me> UpdatePhoneAsync(AccountResolution account, string? phone, CancellationToken ct)
    {
        var actor = AccountClaims.RequireActor(account);
        var value = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
        if (value is not null && !PhonePattern().IsMatch(value))
        {
            const string message = "Use 5 to 32 digits, spaces or + - ( ) .";
            throw new AppException(ErrorCodes.ValidationFailed, message)
            {
                Errors = new Dictionary<string, string[]> { ["phone"] = [message] },
            };
        }

        await using var db = await contexts.CreateDbContextAsync(ct);
        var stamp = Guid.NewGuid().ToString();
        var changed = await db.Users.Where(u => u.Id == actor.UserId && !u.IsDeleted)
            .ExecuteUpdateAsync(set => set
                .SetProperty(u => u.PhoneNumber, value)
                .SetProperty(u => u.ConcurrencyStamp, stamp), ct);
        if (changed == 0)
            throw new AppException(ErrorCodes.NotFound, "Your account was not found.");

        return await GetAsync(account, ct);
    }

    private TokenIdentity ReadIdentity(string providerKey, ClaimsPrincipal principal)
    {
        if (!options.Value.Providers.TryGetValue(providerKey, out var provider))
            throw new AppException(ErrorCodes.Unauthenticated, "Sign in to continue.");

        var subject = principal.FindFirst("sub")?.Value;
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > SubjectMaxLength)
            throw new AppException(ErrorCodes.Unauthenticated, "Sign in to continue.");

        var email = Text(principal, provider.EmailClaim);
        if (email?.Length > TextMaxLength)
            email = null;

        var verified = email is not null && string.Equals(
            principal.FindFirst(provider.EmailVerifiedClaim)?.Value, "true", StringComparison.OrdinalIgnoreCase);

        return new TokenIdentity(providerKey, provider, subject, email, verified, Text(principal, provider.NameClaim),
            RoleMapping.Map(principal, provider));
    }

    private static string? Text(ClaimsPrincipal principal, string claimType)
    {
        var value = principal.FindFirst(claimType)?.Value.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private async Task<AccountResolution> ResolveOnceAsync(TokenIdentity identity, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);

        var login = await db.UserLogins.AsNoTracking().SingleOrDefaultAsync(
            l => l.LoginProvider == identity.ProviderKey && l.ProviderKey == identity.Subject, ct);
        if (login is not null)
        {
            // The database compares without case; a subject is case-sensitive.
            if (!string.Equals(login.ProviderKey, identity.Subject, StringComparison.Ordinal))
                return identity.Unlinked(LinkStatus.LinkedElsewhere);

            var known = await db.Users.SingleAsync(u => u.Id == login.UserId, ct);
            if (known.IsDeleted)
                return identity.Unlinked(LinkStatus.LinkedElsewhere);

            if (Refresh(known, identity))
                await db.SaveChangesAsync(ct);

            return identity.Linked(known);
        }

        var candidates = new List<ApplicationUser>();
        if (identity.Email is not null)
        {
            var normalized = Normalize(identity.Email);
            // Never an account that an unverified sign-in created: it has a login and an unconfirmed address.
            var matches = await db.Users
                .Where(u => u.NormalizedEmail == normalized
                    && (u.EmailConfirmed || !db.UserLogins.Any(l => l.UserId == u.Id)))
                .OrderBy(u => u.Id).ToListAsync(ct);
            // The database also treats different characters as equal, such as "ß" and "SS".
            candidates = matches
                .Where(u => string.Equals(u.NormalizedEmail, normalized, StringComparison.Ordinal)).ToList();
        }

        if (candidates.Count == 0)
            return await CreateAsync(db, identity, ct);

        if (candidates.Count > 1)
            return identity.Unlinked(LinkStatus.LinkedElsewhere);

        var user = candidates[0];
        if (!identity.EmailVerified)
            return identity.Unlinked(LinkStatus.EmailUnverified);

        if (user.IsDeleted || await db.UserLogins.AnyAsync(
                l => l.UserId == user.Id && l.LoginProvider == identity.ProviderKey, ct))
            return identity.Unlinked(LinkStatus.LinkedElsewhere);

        db.UserLogins.Add(identity.LoginFor(user.Id));
        user.EmailConfirmed = true;
        Refresh(user, identity);
        // The account row changes with every link, so two links at once cannot both pass the check above.
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Linked a sign-in of {Provider} to account {UserId}", identity.ProviderKey, user.Id);

        return identity.Linked(user);
    }

    private async Task<AccountResolution> CreateAsync(CoreDbContext db, TokenIdentity identity, CancellationToken ct)
    {
        // NormalizedUserName stays null: its index ignores case, and subjects may differ by case only.
        var user = new ApplicationUser
        {
            UserName = UserName(identity),
            Email = identity.Email,
            NormalizedEmail = identity.Email is null ? null : Normalize(identity.Email),
            EmailConfirmed = identity.EmailVerified,
            Name = identity.Name,
            SecurityStamp = Guid.NewGuid().ToString(),
        };
        db.Users.Add(user);
        db.UserLogins.Add(identity.LoginFor(user.Id));
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Created account {UserId} for a sign-in of {Provider}", user.Id, identity.ProviderKey);

        return identity.Linked(user);
    }

    /// <summary>Takes name and email from the token. A claim the token does not carry changes nothing.</summary>
    private static bool Refresh(ApplicationUser user, TokenIdentity identity)
    {
        var changed = false;
        if (identity.Name is not null && identity.Name != user.Name)
        {
            user.Name = identity.Name;
            changed = true;
        }

        if (identity.Email is not null)
        {
            var normalized = Normalize(identity.Email);
            // A new address is only as verified as the token says. A known one never loses the mark.
            var confirmed = identity.EmailVerified
                || (user.EmailConfirmed && normalized == user.NormalizedEmail);
            if (identity.Email != user.Email || normalized != user.NormalizedEmail || confirmed != user.EmailConfirmed)
            {
                user.Email = identity.Email;
                user.NormalizedEmail = normalized;
                user.EmailConfirmed = confirmed;
                changed = true;
            }
        }

        if (changed)
            user.ConcurrencyStamp = Guid.NewGuid().ToString();

        return changed;
    }

    // As Identity normalised the addresses of the existing accounts.
    private static string Normalize(string email) => email.Normalize().ToUpperInvariant();

    private static string UserName(TokenIdentity identity)
    {
        var name = $"{identity.ProviderKey}|{identity.Subject}";
        return name.Length <= TextMaxLength
            ? name
            : $"{identity.ProviderKey}|{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity.Subject)))}";
    }

    [GeneratedRegex(@"^[0-9 +\-().]{5,32}\z")]
    private static partial Regex PhonePattern();

    private sealed record TokenIdentity(string ProviderKey, AccountProviderOptions Provider, string Subject,
        string? Email, bool EmailVerified, string? Name, IReadOnlySet<string> Roles)
    {
        public AccountResolution Unlinked(LinkStatus status) => new(ProviderKey, status, null, Name, Email);

        public AccountResolution Linked(ApplicationUser user) => new(ProviderKey, LinkStatus.Ok,
            new Actor(user.Id, user.Name ?? user.Email ?? "", Roles), user.Name, user.Email);

        public IdentityUserLogin<string> LoginFor(string userId) => new()
        {
            LoginProvider = ProviderKey,
            ProviderKey = Subject,
            ProviderDisplayName = Provider.DisplayName,
            UserId = userId,
        };
    }
}
