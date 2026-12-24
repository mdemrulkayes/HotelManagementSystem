using System.Threading;
using System.Threading.Tasks;
using Business.Catalog;
using Common.Contracts.Catalog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HotelManagementSystem.Api.Controllers;

[Route("api/search-options")]
[ApiController]
[AllowAnonymous]
public sealed class SearchOptionsController : ControllerBase
{
    /// <summary>Active hotels with their dates, room types and amenities for the search form (E4).</summary>
    [HttpGet]
    [ProducesResponseType<SearchOptions>(200)]
    public Task<SearchOptions> Get([FromServices] GetSearchOptions getSearchOptions,
        CancellationToken cancellationToken) =>
        getSearchOptions.HandleAsync(cancellationToken);
}
