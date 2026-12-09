using EventTicketing.Shared;
using EventTicketing.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EventTicketing.Web.Controllers;

/// <summary>Member booking flow: reserve tickets and view "My Bookings".</summary>
[Authorize]
public class ReservationsController(IEventApiClient api) : Controller
{
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(int eventId, int quantity)
    {
        var result = await api.CreateReservationAsync(new CreateReservationRequest(eventId, quantity));

        if (!result.Succeeded)
        {
            // Sold out, not enough tickets, or overlaps an existing booking: show the API's reason.
            TempData["Error"] = result.Error!.Message;
            return RedirectToAction("Details", "Events", new { id = eventId });
        }

        TempData["Success"] = $"You're booked for {result.Value!.EventTitle} ({result.Value.Quantity} ticket(s)).";
        return RedirectToAction(nameof(Mine));
    }

    public async Task<IActionResult> Mine()
    {
        var reservations = await api.GetMyReservationsAsync();
        return View(reservations);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id)
    {
        var result = await api.CancelReservationAsync(id);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded
            ? $"Cancelled your booking for {result.Value!.EventTitle}."
            : result.Error!.Message;
        return RedirectToAction(nameof(Mine));
    }
}
