using EventTicketing.Shared;

namespace EventTicketing.Api.Models;

public class Event
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public EventCategory Category { get; set; }
    public string Venue { get; set; } = "";
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public int TotalTickets { get; set; }

    /// <summary>
    /// Kept in the row (not computed from reservations) so a booking can claim tickets with one
    /// conditional UPDATE: "... SET TicketsRemaining -= q WHERE TicketsRemaining >= q".
    /// </summary>
    public int TicketsRemaining { get; set; }

    public string Description { get; set; } = "";

    public List<Reservation> Reservations { get; set; } = [];

    public EventDto ToDto() => new(Id, Title, Category, Venue, StartTime, EndTime,
        TotalTickets, TicketsRemaining, Description);
}
