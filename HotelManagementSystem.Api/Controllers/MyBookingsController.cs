using System.Threading;
using System.Threading.Tasks;
using Business.Accounts;
using Business.Bookings;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HotelManagementSystem.Api.Controllers;

/// <summary>E10 and E14: the guest's own bookings and cancelling one. Other booking routes are in <see cref="BookingsController"/>.</summary>
[Route("api/bookings")]
[ApiController]
[Authorize(Policy = AuthPolicies.Guest)]
public sealed class MyBookingsController : ControllerBase
{
    /// <summary>The caller's bookings, newest first, 20 a page (E10). A page below 1 is a 400.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<MyBooking>>(200)]
    [ProducesResponseType<ProblemDetails>(400)]
    public Task<PagedResult<MyBooking>> List([FromServices] ListMyBookings list, CancellationToken cancellationToken,
        [FromQuery] int page = 1) =>
        list.HandleAsync(AccountClaims.RequireActor(User), page, cancellationToken);

    /// <summary>
    /// Cancels the caller's own Confirmed booking inside its window (E14). Always under the owner's rule, whatever
    /// roles the caller has. 404 for another person's booking, 409 when the rule refuses or the status changed.
    /// </summary>
    [HttpPost("{id:int}/cancel")]
    [ProducesResponseType<MyBooking>(200)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<MyBooking> Cancel(int id, [FromServices] CancelBooking cancel, [FromServices] GetMyBooking get,
        CancellationToken cancellationToken)
    {
        var actor = AccountClaims.RequireActor(User);
        await cancel.HandleAsync(actor, id, CancelRule.Owner, null, cancellationToken);
        return await get.HandleAsync(actor, id, cancellationToken);
    }
}
