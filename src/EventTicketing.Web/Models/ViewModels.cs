using System.ComponentModel.DataAnnotations;
using EventTicketing.Shared;

namespace EventTicketing.Web.Models;

public class EventListViewModel
{
    public IReadOnlyList<EventDto> Events { get; init; } = [];
    public EventCategory? SelectedCategory { get; init; }
}

public class EventDetailsViewModel
{
    public required EventDto Event { get; init; }
    public bool AlreadyBooked { get; init; }
    public int MaxQuantity => Math.Min(4, Event.TicketsRemaining);
}

public class AdminReservationsViewModel
{
    public IReadOnlyList<ReservationDto> Reservations { get; init; } = [];
    public IReadOnlyList<EventDto> Events { get; init; } = [];
    public int? SelectedEventId { get; init; }
}

/// <summary>Create/Edit form for admins. Validated in the browser and on the server.</summary>
public class EventFormViewModel : IValidatableObject
{
    public int? Id { get; set; }

    [Required, StringLength(100)]
    public string Title { get; set; } = "";

    [Required]
    public EventCategory? Category { get; set; }

    [Required, StringLength(100)]
    public string Venue { get; set; } = "";

    [Required, Display(Name = "Start time")]
    public DateTime? StartTime { get; set; }

    [Required, Display(Name = "End time")]
    public DateTime? EndTime { get; set; }

    [Range(1, 10000), Display(Name = "Total tickets")]
    public int TotalTickets { get; set; } = 50;

    [Required, StringLength(1000)]
    public string Description { get; set; } = "";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartTime.HasValue && EndTime.HasValue && EndTime <= StartTime)
            yield return new ValidationResult("End time must be after start time.", [nameof(EndTime)]);
    }

    public EventUpsertRequest ToRequest() =>
        new(Title.Trim(), Category!.Value, Venue.Trim(), StartTime!.Value, EndTime!.Value,
            TotalTickets, Description.Trim());

    public static EventFormViewModel FromDto(EventDto e) => new()
    {
        Id = e.Id,
        Title = e.Title,
        Category = e.Category,
        Venue = e.Venue,
        StartTime = e.StartTime,
        EndTime = e.EndTime,
        TotalTickets = e.TotalTickets,
        Description = e.Description
    };
}

public class ErrorViewModel
{
    public string? RequestId { get; set; }
    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);
}
