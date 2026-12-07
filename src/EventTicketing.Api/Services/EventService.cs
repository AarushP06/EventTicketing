using EventTicketing.Api.Data;
using EventTicketing.Api.Models;
using EventTicketing.Shared;
using Microsoft.EntityFrameworkCore;

namespace EventTicketing.Api.Services;

public class EventService(EventTicketingDbContext db)
{
    public async Task<List<EventDto>> GetEventsAsync(EventCategory? category)
    {
        var query = db.Events.AsNoTracking();
        if (category is not null)
            query = query.Where(e => e.Category == category);

        var events = await query.OrderBy(e => e.StartTime).ThenBy(e => e.Id).ToListAsync();
        return events.Select(e => e.ToDto()).ToList();
    }

    public async Task<EventDto?> GetEventAsync(int id) =>
        (await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id))?.ToDto();

    public async Task<ServiceResult<EventDto>> CreateEventAsync(EventUpsertRequest request)
    {
        if (Validate(request) is { } error) return ServiceResult<EventDto>.Invalid(error);

        var ev = new Event
        {
            Title = request.Title.Trim(),
            Category = request.Category,
            Venue = request.Venue.Trim(),
            StartTime = request.StartTime,
            EndTime = request.EndTime,
            TotalTickets = request.TotalTickets,
            TicketsRemaining = request.TotalTickets,
            Description = request.Description?.Trim() ?? ""
        };
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        return ServiceResult<EventDto>.Ok(ev.ToDto());
    }

    public async Task<ServiceResult<EventDto>> UpdateEventAsync(int id, EventUpsertRequest request)
    {
        if (Validate(request) is { } error) return ServiceResult<EventDto>.Invalid(error);

        var title = request.Title.Trim();
        var venue = request.Venue.Trim();
        var description = request.Description?.Trim() ?? "";
        var total = request.TotalTickets;

        // One atomic UPDATE: the "reserved" count (TotalTickets - TicketsRemaining) is read and kept
        // in the same statement, so a booking that lands at the same moment can't be lost or oversold.
        var updated = await db.Events
            .Where(e => e.Id == id && e.TotalTickets - e.TicketsRemaining <= total)
            .ExecuteUpdateAsync(s => s
                .SetProperty(e => e.Title, title)
                .SetProperty(e => e.Category, request.Category)
                .SetProperty(e => e.Venue, venue)
                .SetProperty(e => e.StartTime, request.StartTime)
                .SetProperty(e => e.EndTime, request.EndTime)
                .SetProperty(e => e.Description, description)
                .SetProperty(e => e.TicketsRemaining, e => total - (e.TotalTickets - e.TicketsRemaining))
                .SetProperty(e => e.TotalTickets, total));

        if (updated == 0)
        {
            var existing = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id);
            if (existing is null) return ServiceResult<EventDto>.NotFound();

            var reserved = existing.TotalTickets - existing.TicketsRemaining;
            return ServiceResult<EventDto>.Invalid(
                $"Total tickets can't be lower than the {reserved} already reserved.");
        }

        var ev = await db.Events.AsNoTracking().FirstAsync(e => e.Id == id);
        return ServiceResult<EventDto>.Ok(ev.ToDto());
    }

    private static string? Validate(EventUpsertRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Title)) return "Title is required.";
        if (r.Title.Trim().Length > 200) return "Title must be 200 characters or fewer.";
        if (string.IsNullOrWhiteSpace(r.Venue)) return "Venue is required.";
        if (r.Venue.Trim().Length > 200) return "Venue must be 200 characters or fewer.";
        if (r.Description?.Length > 2000) return "Description must be 2000 characters or fewer.";
        if (!Enum.IsDefined(r.Category)) return "Unknown category.";
        if (r.EndTime <= r.StartTime) return "End time must be after start time.";
        if (r.TotalTickets < 1) return "An event needs at least 1 ticket.";
        if (r.TotalTickets > 100_000) return "An event can't have more than 100,000 tickets.";
        return null;
    }
}
