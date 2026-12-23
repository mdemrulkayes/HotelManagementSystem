using System.Threading.Tasks;
using Business.Bookings;
using Business.Core;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HotelManagementSystem.Api.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class RoomOrderController : ControllerBase
    {
        private readonly IRoomOrderDetailsRepository _repository;

        public RoomOrderController(IRoomOrderDetailsRepository repository)
        {
            _repository = repository;
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] RoomOrderDTO details)
        {
            if (ModelState.IsValid)
            {
                var result = await _repository.Create(details.ToNewOrder());
                return Ok(result.ToDto());
            }
            else
            {
                return BadRequest(new ErrorModel()
                {
                    ErrorMessage = "Please fill all the fields."
                });
            }
        }

        [HttpPost("mark_payment_successful")]
        public async Task<IActionResult> PaymentSuccessful([FromBody] RoomOrderDTO details)
        {
            var result = await _repository.MarkAsPaymentSuccessful(details.Id);
            if (result == null)
            {
                return BadRequest(new ErrorModel()
                {
                    ErrorMessage = "Can not mark payment as successful"
                });
            }
            return Ok(result.ToDto());
        }
    }
}
