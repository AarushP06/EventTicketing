using EventTicketing.Api.Services;
using EventTicketing.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EventTicketing.Api.Controllers;

[Route("api/reservations")]
[Authorize]
public class ReservationsController(BookingService bookings, ILogger<ReservationsController> logger) : ApiControllerBase
{
    /// <summary>Reserve tickets for the signed-in member.</summary>
    [HttpPost]
    [ProducesResponseType<ReservationDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ReservationDto>> Create(CreateReservationRequest request)
    {
        if (string.IsNullOrEmpty(MemberId)) return Unauthorized();

        var result = await bookings.ReserveAsync(MemberId, MemberEmail, request);
        if (!result.Succeeded)
        {
            logger.LogWarning("ReservationRejected EventId={EventId} Code={Code}", request.EventId, result.Error!.Code);
            return Failure(result);
        }
        logger.LogInformation("ReservationCreated ReservationId={ReservationId} EventId={EventId} Quantity={Quantity}",
            result.Value!.Id, request.EventId, request.Quantity);
        return Created($"/api/reservations/{result.Value!.Id}", result.Value);
    }

    /// <summary>The signed-in member's own reservations.</summary>
    [HttpGet("mine")]
    public async Task<ActionResult<List<ReservationDto>>> Mine() =>
        await bookings.GetReservationsAsync(MemberId);

    /// <summary>Every reservation (admin only).</summary>
    [HttpGet]
    [Authorize(Roles = Roles.Admin)]
    public async Task<ActionResult<List<ReservationDto>>> GetAll() =>
        await bookings.GetReservationsAsync(null);
}
