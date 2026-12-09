using EventTicketing.Web.Data;
using EventTicketing.Web.Models;
using EventTicketing.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EventTicketing.Web.Controllers;

/// <summary>Admin: maintain event listings and ticket availability.</summary>
[Authorize(Roles = Roles.Admin)]
[Route("Admin/Events")]
public class AdminEventsController(IEventApiClient api) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        var events = await api.GetEventsAsync();
        return View(events);
    }

    [HttpGet("Create")]
    public IActionResult Create()
    {
        var start = DateTime.Today.AddDays(14).AddHours(19);
        return View("Form", new EventFormViewModel { StartTime = start, EndTime = start.AddHours(2) });
    }

    [HttpPost("Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(EventFormViewModel model)
    {
        if (!ModelState.IsValid) return View("Form", model);

        var result = await api.CreateEventAsync(model.ToRequest());
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View("Form", model);
        }

        TempData["Success"] = $"Created \"{result.Value!.Title}\".";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("Edit/{id:int}")]
    public async Task<IActionResult> Edit(int id)
    {
        var ev = await api.GetEventAsync(id);
        if (ev is null) return NotFound();
        return View("Form", EventFormViewModel.FromDto(ev));
    }

    [HttpPost("Edit/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, EventFormViewModel model)
    {
        model.Id = id;
        if (!ModelState.IsValid) return View("Form", model);

        var result = await api.UpdateEventAsync(id, model.ToRequest());
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View("Form", model);
        }

        TempData["Success"] = $"Saved \"{result.Value!.Title}\".";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Delete/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var result = await api.DeleteEventAsync(id);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded
            ? "Event deleted."
            : result.Error!.Message;
        return RedirectToAction(nameof(Index));
    }
}
