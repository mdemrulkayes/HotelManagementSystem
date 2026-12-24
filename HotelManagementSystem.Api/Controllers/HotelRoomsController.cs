using System.Threading.Tasks;
using Business.Core;
using Common.Contracts.Accounts;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace HotelManagementSystem.Api.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Policy = AuthPolicies.Guest)]
    public class HotelRoomsController : ControllerBase
    {
        private readonly IHotelRepository _hotelRepository;
        public HotelRoomsController(IHotelRepository hotelRepository)
        {
            _hotelRepository = hotelRepository;
        }

        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> GetHotelRooms()
        {
            var allRooms = await _hotelRepository.GetAllHotelRooms();
            return Ok(allRooms);
        }

        [HttpGet("{roomId}")]
        public async Task<IActionResult> GetHotelRoom(int? roomId)
        {
            if (roomId == null)
            {
                return BadRequest(
                    new ErrorModel()
                    {
                        Title = "",
                        ErrorMessage = "Invalid room Id",
                        StatusCode = StatusCodes.Status400BadRequest
                    }
                );
            }

            var roomDetails = await _hotelRepository.GetHotelRoom(roomId.Value);
            if (roomDetails == null)
            {
                return NotFound(
                    new ErrorModel()
                    {
                        Title = "",
                        ErrorMessage = "Room details not found",
                        StatusCode = StatusCodes.Status404NotFound
                    }
                );
            }

            return Ok(roomDetails);
        }
    }
}
