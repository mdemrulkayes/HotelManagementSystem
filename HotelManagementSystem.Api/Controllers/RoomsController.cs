using System.Threading;
using System.Threading.Tasks;
using Business.Accounts;
using Business.Bookings;
using Business.Rooms;
using Common.Contracts.Accounts;
using Common.Contracts.Rooms;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HotelManagementSystem.Api.Controllers;

[Route("api/rooms")]
[ApiController]
[Authorize(Policy = AuthPolicies.Guest)]
public sealed class RoomsController : ControllerBase
{
    /// <summary>Rooms a visitor may be offered, 50 a page (E5). Anyone may call it.</summary>
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType<RoomSearchResult>(200)]
    [ProducesResponseType<ProblemDetails>(400)]
    public Task<RoomSearchResult> Search([FromQuery] RoomSearch search, [FromServices] SearchRooms searchRooms,
        CancellationToken cancellationToken) =>
        searchRooms.HandleAsync(search, cancellationToken);

    /// <summary>One room for a signed-in guest (E6).</summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType<RoomDetails>(200)]
    [ProducesResponseType<ProblemDetails>(401)]
    [ProducesResponseType<ProblemDetails>(403)]
    [ProducesResponseType<ProblemDetails>(404)]
    public Task<RoomDetails> Get(int id, [FromServices] GetRoom getRoom, CancellationToken cancellationToken) =>
        getRoom.HandleAsync(AccountClaims.RequireActor(User), id, cancellationToken);

    /// <summary>The price of a stay and whether it is free (E7).</summary>
    [HttpGet("{id:int}/quote")]
    [ProducesResponseType<Quote>(200)]
    [ProducesResponseType<ProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(401)]
    [ProducesResponseType<ProblemDetails>(403)]
    [ProducesResponseType<ProblemDetails>(404)]
    public Task<Quote> GetQuote(int id, [FromQuery] StayQuery stay, [FromServices] GetQuote getQuote,
        CancellationToken cancellationToken) =>
        getQuote.HandleAsync(AccountClaims.RequireActor(User), id, stay, cancellationToken);
}
