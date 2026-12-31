using System.Threading;
using System.Threading.Tasks;
using Business.Accounts;
using Business.Bookings;
using Common.Contracts.Accounts;
using Common.Contracts.Bookings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HotelManagementSystem.Api.Controllers;

/// <summary>E9 and E11. E12 and E13 are in the payments controller; E10 and E14 arrive with slice 5.</summary>
[Route("api/bookings")]
[ApiController]
[Authorize(Policy = AuthPolicies.Guest)]
public sealed class BookingsController : ControllerBase
{
    /// <summary>
    /// Holds a room and opens the payment (E9). 201 for a new hold, 200 when the caller's own live hold for the same
    /// room and dates is resumed. Only the room, dates and guests are read; anything else in the body is ignored.
    /// </summary>
    [HttpPost]
    [ProducesResponseType<CheckoutResult>(201)]
    [ProducesResponseType<CheckoutResult>(200)]
    [ProducesResponseType<ProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    [ProducesResponseType<ProblemDetails>(503)]
    public async Task<IActionResult> Create([FromBody] CheckoutRequest request, [FromServices] CreateBooking createBooking,
        CancellationToken cancellationToken)
    {
        var result = await createBooking.HandleAsync(AccountClaims.RequireActor(User), request, cancellationToken);
        return result.Resumed
            ? Ok(result)
            : CreatedAtAction(nameof(Get), new { id = result.BookingId }, result);
    }

    /// <summary>One of the caller's own bookings (E11). Someone else's booking is not found.</summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType<BookingResult>(200)]
    [ProducesResponseType<ProblemDetails>(404)]
    public Task<BookingResult> Get(int id, [FromServices] GetBooking getBooking, CancellationToken cancellationToken) =>
        getBooking.HandleAsync(AccountClaims.RequireActor(User), id, cancellationToken);
}
