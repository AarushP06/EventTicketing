using EventTicketing.Shared;
using EventTicketing.Web.Models;
using EventTicketing.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace EventTicketing.Web.Controllers;

/// <summary>Public event browsing. Anyone can look; reserving requires sign-in.</summary>
public class EventsController(IEventApiClient api) : Controller
{
    public async Task<IActionResult> Index(EventCategory? category, string? search, DateOnly? from, DateOnly? to)
    {
        var events = await api.GetEventsAsync(category, search, from, to);
        return View(new EventListViewModel
        {
            Events = events, SelectedCategory = category, Search = search, From = from, To = to
        });
    }

    public async Task<IActionResult> Calendar(DateOnly? date, string? view)
    {
        var selected = date ?? DateOnly.FromDateTime(DateTime.Today);
        var isWeek = string.Equals(view, "week", StringComparison.OrdinalIgnoreCase);
        var firstOfMonth = new DateOnly(selected.Year, selected.Month, 1);
        var anchor = isWeek ? selected : firstOfMonth;
        var start = anchor.AddDays(-((int)anchor.DayOfWeek + 6) % 7);
        var last = isWeek ? start.AddDays(6) : firstOfMonth.AddMonths(1).AddDays(-1);
        var end = isWeek ? last : last.AddDays(6 - ((int)last.DayOfWeek + 6) % 7);
        var events = await api.GetEventsAsync(from: start, to: end);
        var byDate = events.GroupBy(e => DateOnly.FromDateTime(e.StartTime))
            .ToDictionary(g => g.Key, g => (IReadOnlyList<EventDto>)g.ToList());

        return View(new EventCalendarViewModel
        {
            SelectedDate = selected,
            StartDate = start,
            EndDate = end,
            PreviousDate = isWeek ? selected.AddDays(-7) : firstOfMonth.AddMonths(-1),
            NextDate = isWeek ? selected.AddDays(7) : firstOfMonth.AddMonths(1),
            IsWeek = isWeek,
            Days = Enumerable.Range(0, end.DayNumber - start.DayNumber + 1)
                .Select(offset =>
                {
                    var day = start.AddDays(offset);
                    return new CalendarDayViewModel
                    {
                        Date = day,
                        IsCurrentMonth = day.Month == selected.Month,
                        Events = byDate.GetValueOrDefault(day) ?? []
                    };
                }).ToList()
        });
    }

    public async Task<IActionResult> Details(int id)
    {
        var ev = await api.GetEventAsync(id);
        if (ev is null) return NotFound();

        var alreadyBooked = false;
        if (User.Identity?.IsAuthenticated == true)
        {
            var mine = await api.GetMyReservationsAsync();
            alreadyBooked = mine.Any(r => r.EventId == id
                && (r.Status is ReservationStatus.Pending or ReservationStatus.Approved));
        }

        return View(new EventDetailsViewModel { Event = ev, AlreadyBooked = alreadyBooked });
    }
}
