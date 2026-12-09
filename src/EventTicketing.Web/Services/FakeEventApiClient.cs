using System.Security.Claims;
using EventTicketing.Shared;

namespace EventTicketing.Web.Services;

/// <summary>
/// In-memory stand-in for the WebAPI (Api:UseFakeApi = true). It applies the same booking rules
/// the real API must enforce, so the frontend can be built and demoed before the API is ready.
/// Data resets every time the app restarts.
/// </summary>
public class FakeEventStore
{
    private readonly object _lock = new();
    private readonly List<EventDto> _events;
    private readonly List<ReservationDto> _reservations = [];
    private int _nextEventId;
    private int _nextReservationId = 1;

    public FakeEventStore()
    {
        var day = DateTime.Today.AddDays(7);
        _events =
        [
            Make(1, "Indie Night Live", EventCategory.Concert, "Riverside Music Hall", day.AddHours(20), 3, 120,
                "Three local indie bands share the stage for one night."),
            Make(2, "Jazz on the South Shore", EventCategory.Concert, "Brossard Cultural Centre", day.AddDays(3).AddHours(19.5), 2.5, 80,
                "An evening of jazz standards with a five-piece ensemble."),
            Make(3, "Acoustic Sessions", EventCategory.Concert, "Old Port Lounge", day.AddDays(10).AddHours(19), 2, 2,
                "Intimate acoustic sets. Very limited seating."),
            Make(4, "Intro to Pottery", EventCategory.Workshop, "Maker Studio", day.AddDays(1).AddHours(10), 3, 12,
                "Hands-on beginner class. All materials included."),
            Make(5, "Build Your First Website", EventCategory.Workshop, "City Library, Room B", day.AddDays(5).AddHours(13), 4, 25,
                "Learn HTML and CSS basics and leave with a live page."),
            Make(6, "Street Photography Walk", EventCategory.Workshop, "Meet at Central Station", day.AddDays(8).AddHours(9), 3, 0,
                "A guided walk covering composition and light. Sold out."),
            Make(7, "Stand-Up Showcase", EventCategory.Comedy, "Laugh Track Club", day.AddHours(21), 2, 60,
                "Five up-and-coming comics, 15 minutes each."),
            Make(8, "Improv Jam", EventCategory.Comedy, "Black Box Theatre", day.AddDays(4).AddHours(20), 1.5, 40,
                "Audience suggestions drive every scene."),
            Make(9, "Late Night Comedy Hour", EventCategory.Comedy, "Laugh Track Club", day.AddDays(4).AddHours(21), 1, 50,
                "A headliner set to close the week. Overlaps with Improv Jam for conflict testing.")
        ];
        _nextEventId = _events.Max(e => e.Id) + 1;
    }

    private static EventDto Make(int id, string title, EventCategory category, string venue,
        DateTime start, double hours, int tickets, string description) =>
        new(id, title, category, venue, start, start.AddHours(hours), Math.Max(tickets, 1),
            tickets, description);

    public IReadOnlyList<EventDto> GetEvents(EventCategory? category)
    {
        lock (_lock)
            return _events.Where(e => category is null || e.Category == category)
                .OrderBy(e => e.StartTime).ToList();
    }

    public EventDto? GetEvent(int id)
    {
        lock (_lock) return _events.FirstOrDefault(e => e.Id == id);
    }

    public ApiResult<EventDto> CreateEvent(EventUpsertRequest r)
    {
        if (Validate(r) is { } error) return ApiResult<EventDto>.Fail(error);
        lock (_lock)
        {
            var created = new EventDto(_nextEventId++, r.Title, r.Category, r.Venue, r.StartTime, r.EndTime,
                r.TotalTickets, r.TotalTickets, r.Description);
            _events.Add(created);
            return ApiResult<EventDto>.Ok(created);
        }
    }

    public ApiResult<EventDto> UpdateEvent(int id, EventUpsertRequest r)
    {
        if (Validate(r) is { } error) return ApiResult<EventDto>.Fail(error);
        lock (_lock)
        {
            var index = _events.FindIndex(e => e.Id == id);
            if (index < 0) return ApiResult<EventDto>.Fail(ApiErrorCodes.NotFound, "That event no longer exists.");

            var existing = _events[index];
            var reserved = existing.TotalTickets - existing.TicketsRemaining;
            if (r.TotalTickets < reserved)
                return ApiResult<EventDto>.Fail(ApiErrorCodes.Validation,
                    $"Total tickets can't be lower than the {reserved} already reserved.");

            var updated = new EventDto(id, r.Title, r.Category, r.Venue, r.StartTime, r.EndTime,
                r.TotalTickets, r.TotalTickets - reserved, r.Description);
            _events[index] = updated;
            return ApiResult<EventDto>.Ok(updated);
        }
    }

    public ApiResult<ReservationDto> Reserve(string memberId, string memberEmail, CreateReservationRequest r)
    {
        if (r.Quantity is < 1 or > 4)
            return ApiResult<ReservationDto>.Fail(ApiErrorCodes.Validation, "You can reserve between 1 and 4 tickets.");

        lock (_lock) // the real API must make this check-and-update atomic too (see Risks in the proposal)
        {
            var index = _events.FindIndex(e => e.Id == r.EventId);
            if (index < 0) return ApiResult<ReservationDto>.Fail(ApiErrorCodes.NotFound, "That event no longer exists.");
            var ev = _events[index];

            if (ev.TicketsRemaining == 0)
                return ApiResult<ReservationDto>.Fail(ApiErrorCodes.SoldOut, "Sorry, this event is sold out.");
            if (ev.TicketsRemaining < r.Quantity)
                return ApiResult<ReservationDto>.Fail(ApiErrorCodes.NotEnoughTickets,
                    $"Only {ev.TicketsRemaining} ticket(s) left for this event.");

            var clash = _reservations.FirstOrDefault(x => x.MemberId == memberId
                && x.StartTime < ev.EndTime && ev.StartTime < x.EndTime);
            if (clash is not null)
                return ApiResult<ReservationDto>.Fail(ApiErrorCodes.BookingConflict, clash.EventId == ev.Id
                    ? "You already have a booking for this event."
                    : $"This overlaps with your booking for \"{clash.EventTitle}\".");

            _events[index] = ev with { TicketsRemaining = ev.TicketsRemaining - r.Quantity };
            var reservation = new ReservationDto(_nextReservationId++, ev.Id, ev.Title, ev.Venue,
                ev.StartTime, ev.EndTime, memberId, memberEmail, r.Quantity, ReservationStatus.Pending, DateTime.Now);
            _reservations.Add(reservation);
            return ApiResult<ReservationDto>.Ok(reservation);
        }
    }

    public IReadOnlyList<ReservationDto> GetReservations(string? memberId)
    {
        lock (_lock)
            return _reservations.Where(x => memberId is null || x.MemberId == memberId)
                .OrderBy(x => x.StartTime).ToList();
    }

    private static ApiError? Validate(EventUpsertRequest r) =>
        r.EndTime <= r.StartTime ? new ApiError(ApiErrorCodes.Validation, "End time must be after start time.")
        : r.TotalTickets < 1 ? new ApiError(ApiErrorCodes.Validation, "An event needs at least 1 ticket.")
        : null;
}

public class FakeEventApiClient(FakeEventStore store, IHttpContextAccessor httpContextAccessor) : IEventApiClient
{
    private ClaimsPrincipal User => httpContextAccessor.HttpContext?.User ?? new ClaimsPrincipal();
    private string MemberId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    private string MemberEmail => User.Identity?.Name ?? "";

    public Task<IReadOnlyList<EventDto>> GetEventsAsync(EventCategory? category = null) =>
        Task.FromResult(store.GetEvents(category));

    public Task<EventDto?> GetEventAsync(int id) => Task.FromResult(store.GetEvent(id));

    public Task<ApiResult<EventDto>> CreateEventAsync(EventUpsertRequest request) =>
        Task.FromResult(store.CreateEvent(request));

    public Task<ApiResult<EventDto>> UpdateEventAsync(int id, EventUpsertRequest request) =>
        Task.FromResult(store.UpdateEvent(id, request));

    public Task<IReadOnlyList<ReservationDto>> GetAllReservationsAsync() =>
        Task.FromResult(store.GetReservations(null));

    public Task<ApiResult<ReservationDto>> CreateReservationAsync(CreateReservationRequest request) =>
        Task.FromResult(store.Reserve(MemberId, MemberEmail, request));

    public Task<IReadOnlyList<ReservationDto>> GetMyReservationsAsync() =>
        Task.FromResult(store.GetReservations(MemberId));
}
