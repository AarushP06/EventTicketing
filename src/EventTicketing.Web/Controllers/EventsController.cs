using EventTicketing.Shared;
using EventTicketing.Web.Models;
using EventTicketing.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace EventTicketing.Web.Controllers;

/// <summary>Public event browsing. Anyone can look; reserving requires sign-in.</summary>
public class EventsController(IEventApiClient api) : Controller
{
    public async Task<IActionResult> Index(EventCategory? category)
    {
        var events = await api.GetEventsAsync(category);
        return View(new EventListViewModel { Events = events, SelectedCategory = category });
    }

    public async Task<IActionResult> Details(int id)
    {
        var ev = await api.GetEventAsync(id);
        if (ev is null) return NotFound();

        var alreadyBooked = false;
        if (User.Identity?.IsAuthenticated == true)
        {
            var mine = await api.GetMyReservationsAsync();
            alreadyBooked = mine.Any(r => r.EventId == id);
        }

        return View(new EventDetailsViewModel { Event = ev, AlreadyBooked = alreadyBooked });
    }
}
