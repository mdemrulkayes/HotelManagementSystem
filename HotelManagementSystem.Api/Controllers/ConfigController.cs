using Business.Accounts;
using Common.Contracts.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.Api.Controllers;

[Route("api/config")]
[ApiController]
[AllowAnonymous]
public sealed class ConfigController : ControllerBase
{
    /// <summary>What the guest site needs before anyone signs in (E1).</summary>
    [HttpGet]
    [ProducesResponseType<PublicConfig>(200)]
    // Payments are never simulated until the fake gateway of slice 4 exists.
    public PublicConfig Get([FromServices] IOptions<AccountOptions> options) =>
        new(options.Value.PublicProviders(), PaymentsSimulated: false);
}
