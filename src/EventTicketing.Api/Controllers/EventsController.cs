using EventTicketing.Api.Services;
using EventTicketing.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EventTicketing.Api.Controllers;

[Route("api/events")]
public class EventsController(EventService events, ILogger<EventsController> logger) : ApiControllerBase
{
    /// <summary>All events, optionally filtered by category, sorted by start time.</summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<ActionResult<List<EventDto>>> GetAll([FromQuery] EventCategory? category) =>
        await events.GetEventsAsync(category);

    [HttpGet("{id:int}")]
    [AllowAnonymous]
    [ProducesResponseType<EventDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<EventDto>> Get(int id) =>
        await events.GetEventAsync(id) is { } ev ? ev : EventNotFound();

    [HttpPost]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<EventDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<EventDto>> Create(EventUpsertRequest request)
    {
        var result = await events.CreateEventAsync(request);
        if (!result.Succeeded) return Failure(result);
        logger.LogInformation("EventCreated EventId={EventId}", result.Value!.Id);
        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<EventDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<EventDto>> Update(int id, EventUpsertRequest request)
    {
        var result = await events.UpdateEventAsync(id, request);
        if (result.Succeeded)
            logger.LogInformation("EventUpdated EventId={EventId}", id);
        return result.Succeeded ? result.Value! : Failure(result);
    }
}
