using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Common.Contracts.Accounts;

namespace Business.Accounts;

/// <summary>Accounts of signed-in people, for both hosts.</summary>
public interface IAccountService
{
    /// <summary>
    /// Finds, links or creates the account of a <b>validated</b> token and maps its roles. Safe to call on every request.
    /// </summary>
    Task<AccountResolution> ResolveAsync(string providerKey, ClaimsPrincipal principal, CancellationToken ct);

    Task<Me> GetAsync(AccountResolution account, CancellationToken ct);

    Task<Me> UpdatePhoneAsync(AccountResolution account, string? phone, CancellationToken ct);
}
