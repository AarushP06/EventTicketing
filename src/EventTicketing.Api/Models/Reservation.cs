using EventTicketing.Shared;

namespace EventTicketing.Api.Models;

public class Reservation
{
    public int Id { get; set; }
    public int EventId { get; set; }
    public Event Event { get; set; } = null!;

    /// <summary>Identity user id from the JWT "sub" claim. Identity tables live in the MVC app's database.</summary>
    public string MemberId { get; set; } = "";
    public string MemberEmail { get; set; } = "";

    public int Quantity { get; set; }
    public ReservationStatus Status { get; set; } = ReservationStatus.Pending;
    public DateTime CreatedAt { get; set; }

    public ReservationDto ToDto() => new(Id, EventId, Event.Title, Event.Venue, Event.StartTime,
        Event.EndTime, MemberId, MemberEmail, Quantity, Status, CreatedAt);
}
