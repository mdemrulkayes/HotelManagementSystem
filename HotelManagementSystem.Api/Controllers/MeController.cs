using System.Threading;
using System.Threading.Tasks;
using Business.Accounts;
using Common.Contracts.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HotelManagementSystem.Api.Controllers;

[Route("api/me")]
[ApiController]
[Authorize(Policy = AuthPolicies.SignedIn)]
public sealed class MeController(IAccountService accounts) : ControllerBase
{
    /// <summary>The caller and whether their sign-in has an account (E2).</summary>
    [HttpGet]
    [ProducesResponseType<Me>(200)]
    [ProducesResponseType<ProblemDetails>(401)]
    public Task<Me> Get(CancellationToken cancellationToken) =>
        accounts.GetAsync(AccountClaims.Read(User), cancellationToken);

    /// <summary>Saves or clears the caller's phone number (E3).</summary>
    [HttpPut("phone")]
    [ProducesResponseType<Me>(200)]
    [ProducesResponseType<ProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(401)]
    [ProducesResponseType<ProblemDetails>(403)]
    public Task<Me> UpdatePhone(UpdatePhoneRequest request, CancellationToken cancellationToken) =>
        accounts.UpdatePhoneAsync(AccountClaims.Read(User), request.Phone, cancellationToken);
}
