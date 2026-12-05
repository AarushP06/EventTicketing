using EventTicketing.Web.Data;
using EventTicketing.Web.Models;
using EventTicketing.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EventTicketing.Web.Controllers;

/// <summary>Admin: review all reservations, optionally filtered by event.</summary>
[Authorize(Roles = Roles.Admin)]
[Route("Admin/Reservations")]
public class AdminReservationsController(IEventApiClient api) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(int? eventId)
    {
        var reservations = await api.GetAllReservationsAsync();
        var events = await api.GetEventsAsync();

        return View(new AdminReservationsViewModel
        {
            Reservations = eventId is null ? reservations : reservations.Where(r => r.EventId == eventId).ToList(),
            Events = events,
            SelectedEventId = eventId
        });
    }
}
