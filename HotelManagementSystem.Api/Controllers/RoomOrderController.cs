using System.Threading;
using System.Threading.Tasks;
using Business.Accounts;
using Business.Bookings;
using Common.Contracts.Accounts;
using Common.Contracts.Bookings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HotelManagementSystem.Api.Controllers;

[Route("api/[controller]")]
[ApiController]
[Authorize(Policy = AuthPolicies.Guest)]
public sealed class RoomOrderController : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<RoomOrderDTO>(200)]
    [ProducesResponseType<ProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    public Task<RoomOrderDTO> Create([FromBody] RoomOrderDTO details, [FromServices] CreateOrder createOrder,
        CancellationToken cancellationToken) =>
        createOrder.HandleAsync(AccountClaims.RequireActor(User), details, cancellationToken);

    [HttpPost("{id:int}/verify")]
    [ProducesResponseType<RoomOrderDTO>(200)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    [ProducesResponseType<ProblemDetails>(503)]
    public Task<RoomOrderDTO> Verify(int id, [FromServices] VerifyOrderPayment verifyPayment,
        CancellationToken cancellationToken) =>
        verifyPayment.HandleAsync(AccountClaims.RequireActor(User), id, cancellationToken);
}
