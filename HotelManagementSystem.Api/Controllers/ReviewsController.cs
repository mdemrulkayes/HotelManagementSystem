using System.Threading;
using System.Threading.Tasks;
using Business.Accounts;
using Business.Reviews;
using Common.Contracts.Accounts;
using Common.Contracts.Reviews;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace HotelManagementSystem.Api.Controllers;

/// <summary>E8 and E15: a room's reviews, public, and the review of an own finished stay.</summary>
[ApiController]
public sealed class ReviewsController : ControllerBase
{
    /// <summary>The visible reviews of a room, 10 a page, and its rating (E8). Anyone may call it. A page below 1 is a 400.</summary>
    [HttpGet("api/rooms/{id:int}/reviews")]
    [AllowAnonymous]
    [ProducesResponseType<RoomReviews>(200)]
    [ProducesResponseType<ProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    public Task<RoomReviews> List(int id, [FromServices] ListRoomReviews list, CancellationToken cancellationToken,
        [FromQuery] int page = 1) =>
        list.HandleAsync(id, page, cancellationToken);

    /// <summary>
    /// Reviews the caller's own Checked-out booking, once (E15). 404 for another person's booking, 409
    /// <c>not_allowed</c> before check-out or <c>already_reviewed</c>.
    /// </summary>
    [HttpPost("api/bookings/{id:int}/review")]
    [Authorize(Policy = AuthPolicies.Guest)]
    [ProducesResponseType<ReviewItem>(201)]
    [ProducesResponseType<ProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<IActionResult> Add(int id, [FromBody] ReviewRequest request, [FromServices] AddReview add,
        CancellationToken cancellationToken)
    {
        var item = await add.HandleAsync(AccountClaims.RequireActor(User), id, request, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, item);
    }
}
