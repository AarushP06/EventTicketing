using EventTicketing.Shared;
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
    public async Task<IActionResult> Index(int? eventId, ReservationStatus? status)
    {
        var reservations = await api.GetAllReservationsAsync();
        var events = await api.GetEventsAsync();

        return View(new AdminReservationsViewModel
        {
            Reservations = reservations.Where(r => (eventId is null || r.EventId == eventId)
                && (status is null || r.Status == status)).ToList(),
            Events = events,
            SelectedEventId = eventId,
            SelectedStatus = status
        });
    }

    [HttpPost("Approve/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(int id, int? eventId, ReservationStatus? status)
    {
        var result = await api.ApproveReservationAsync(id);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded
            ? "Reservation approved."
            : result.Error!.Message;
        return RedirectToAction(nameof(Index), new { eventId, status });
    }

    [HttpPost("Reject/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(int id, int? eventId, ReservationStatus? status)
    {
        var result = await api.RejectReservationAsync(id);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded
            ? "Reservation rejected; tickets returned."
            : result.Error!.Message;
        return RedirectToAction(nameof(Index), new { eventId, status });
    }
}
