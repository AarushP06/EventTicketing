using EventTicketing.Api.Models;
using EventTicketing.Shared;
using Microsoft.EntityFrameworkCore;

namespace EventTicketing.Api.Data;

/// <summary>
/// Sample events and reservations inserted at startup. Existing samples are left alone, while
/// missing ones are added so databases created before the larger demo set are upgraded too.
/// New event dates are relative to today.
/// </summary>
public static class SeedData
{
    public static async Task SeedAsync(EventTicketingDbContext db)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var samples = CreateSampleEvents(DateTime.Today.AddDays(7)).ToList();
            var titles = samples.Select(e => e.Title).ToList();
            var existing = await db.Events.Where(e => titles.Contains(e.Title)).ToListAsync();
            var byTitle = existing.GroupBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.OrderBy(e => e.Id).First(), StringComparer.OrdinalIgnoreCase);

            foreach (var sample in samples.Where(e => !byTitle.ContainsKey(e.Title)))
            {
                db.Events.Add(sample);
                byTitle.Add(sample.Title, sample);
            }
            await db.SaveChangesAsync();

            foreach (var (title, memberId, status, quantity) in SampleReservations())
            {
                var ev = byTitle[title];
                if (await db.Reservations.AnyAsync(r => r.EventId == ev.Id && r.MemberId == memberId))
                    continue;

                if (status is ReservationStatus.Pending or ReservationStatus.Approved)
                {
                    var claimed = await db.Events.Where(e => e.Id == ev.Id && e.TicketsRemaining >= quantity)
                        .ExecuteUpdateAsync(s => s.SetProperty(e => e.TicketsRemaining,
                            e => e.TicketsRemaining - quantity));
                    if (claimed != 1)
                        throw new InvalidOperationException($"Not enough tickets to seed {title}.");
                }

                db.Reservations.Add(new Reservation
                {
                    EventId = ev.Id,
                    MemberId = memberId,
                    MemberEmail = $"{memberId}@example.test",
                    Quantity = quantity,
                    Status = status,
                    CreatedAt = DateTime.UtcNow
                });
            }
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        });
    }

    private static IEnumerable<(string Title, string MemberId, ReservationStatus Status, int Quantity)>
        SampleReservations() =>
    [
        ("Synthwave Night", "seed-pending-concert", ReservationStatus.Pending, 2),
        ("Chamber Music Matinee", "seed-approved-concert", ReservationStatus.Approved, 2),
        ("Folk Stories Live", "seed-rejected-concert", ReservationStatus.Rejected, 1),
        ("Sunset Strings", "seed-cancelled-concert", ReservationStatus.Cancelled, 1),
        ("Watercolor Basics", "seed-pending-workshop", ReservationStatus.Pending, 2),
        ("Weekend Robotics Lab", "seed-approved-workshop", ReservationStatus.Approved, 2),
        ("Bread Baking Basics", "seed-rejected-workshop", ReservationStatus.Rejected, 1),
        ("Intro to Printmaking", "seed-cancelled-workshop", ReservationStatus.Cancelled, 1)
    ];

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
            "A headliner set to close the week. Overlaps with Improv Jam for conflict testing."),
        Make("Synthwave Night", EventCategory.Concert, "Neon Hall", day.AddDays(2).AddHours(20), 2, 90,
            "Electronic live music with retro sounds."),
        Make("Chamber Music Matinee", EventCategory.Concert, "Arts Centre", day.AddDays(6).AddHours(14), 2, 70,
            "An afternoon chamber ensemble."),
        Make("Folk Stories Live", EventCategory.Concert, "Riverside Stage", day.AddDays(9).AddHours(19), 2, 60,
            "Local folk musicians share songs and stories."),
        Make("Sunset Strings", EventCategory.Concert, "Garden Pavilion", day.AddDays(15).AddHours(18), 2, 55,
            "Strings at sunset in the pavilion."),
        Make("Watercolor Basics", EventCategory.Workshop, "Maker Studio", day.AddDays(2).AddHours(10), 3, 20,
            "Practice washes, colour mixing and simple landscapes."),
        Make("Weekend Robotics Lab", EventCategory.Workshop, "Innovation Hub", day.AddDays(7).AddHours(11), 4, 24,
            "Build and program a small robot."),
        Make("Bread Baking Basics", EventCategory.Workshop, "Community Kitchen", day.AddDays(11).AddHours(9), 3, 16,
            "Learn to make a simple loaf from scratch."),
        Make("Intro to Printmaking", EventCategory.Workshop, "Art Room", day.AddDays(16).AddHours(13), 3, 18,
            "Create a print using beginner techniques."),
        Make("Sketch Comedy Night", EventCategory.Comedy, "Black Box Theatre", day.AddDays(6).AddHours(20), 2, 65,
            "A fast-paced evening of original sketches."),
        Make("Open Mic Laughs", EventCategory.Comedy, "Laugh Track Club", day.AddDays(9).AddHours(20), 2, 45,
            "New and returning comics try fresh material."),
        Make("Comedy Improv Workshop", EventCategory.Comedy, "Black Box Theatre", day.AddDays(12).AddHours(15), 2, 30,
            "Playful audience-led improv exercises."),
        Make("Late Laughs", EventCategory.Comedy, "Laugh Track Club", day.AddDays(17).AddHours(21), 2, 50,
            "A late show with guest comedians.")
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
