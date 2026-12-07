using EventTicketing.Api.Models;
using EventTicketing.Shared;
using Microsoft.EntityFrameworkCore;

namespace EventTicketing.Api.Data;

/// <summary>
/// Sample events (three per category) inserted at startup when the Events table is empty.
/// Dates are relative to today so the demo always shows upcoming events. Mirrors the MVC app's
/// FakeEventStore so switching from the fake to the real API looks the same.
/// </summary>
public static class SeedData
{
    public static async Task SeedAsync(EventTicketingDbContext db)
    {
        if (await db.Events.AnyAsync()) return;

        db.Events.AddRange(CreateSampleEvents(DateTime.Today.AddDays(7)));
        await db.SaveChangesAsync();
    }

    public static IEnumerable<Event> CreateSampleEvents(DateTime day) =>
    [
        Make("Indie Night Live", EventCategory.Concert, "Riverside Music Hall", day.AddHours(20), 3, 120,
            "Three local indie bands share the stage for one night."),
        Make("Jazz on the South Shore", EventCategory.Concert, "Brossard Cultural Centre", day.AddDays(3).AddHours(19.5), 2.5, 80,
            "An evening of jazz standards with a five-piece ensemble."),
        Make("Acoustic Sessions", EventCategory.Concert, "Old Port Lounge", day.AddDays(10).AddHours(19), 2, 2,
            "Intimate acoustic sets. Very limited seating."),
        Make("Intro to Pottery", EventCategory.Workshop, "Maker Studio", day.AddDays(1).AddHours(10), 3, 12,
            "Hands-on beginner class. All materials included."),
        Make("Build Your First Website", EventCategory.Workshop, "City Library, Room B", day.AddDays(5).AddHours(13), 4, 25,
            "Learn HTML and CSS basics and leave with a live page."),
        Make("Street Photography Walk", EventCategory.Workshop, "Meet at Central Station", day.AddDays(8).AddHours(9), 3, 15,
            "A guided walk covering composition and light. Sold out.", remaining: 0),
        Make("Stand-Up Showcase", EventCategory.Comedy, "Laugh Track Club", day.AddHours(21), 2, 60,
            "Five up-and-coming comics, 15 minutes each."),
        Make("Improv Jam", EventCategory.Comedy, "Black Box Theatre", day.AddDays(4).AddHours(20), 1.5, 40,
            "Audience suggestions drive every scene."),
        Make("Late Night Comedy Hour", EventCategory.Comedy, "Laugh Track Club", day.AddDays(4).AddHours(21), 1, 50,
            "A headliner set to close the week. Overlaps with Improv Jam for conflict testing.")
    ];

    private static Event Make(string title, EventCategory category, string venue, DateTime start,
        double hours, int tickets, string description, int? remaining = null) => new()
    {
        Title = title,
        Category = category,
        Venue = venue,
        StartTime = start,
        EndTime = start.AddHours(hours),
        TotalTickets = tickets,
        TicketsRemaining = remaining ?? tickets,
        Description = description
    };
}
