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
    private readonly TimeSpan _cancellationNotice;
    private int _nextEventId;
    private int _nextReservationId = 1;

    public FakeEventStore(IConfiguration config)
    {
        _cancellationNotice = TimeSpan.FromHours(config.GetValue("Booking:CancellationNoticeHours", 24));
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
            Make(6, "Street Photography Walk", EventCategory.Workshop, "Meet at Central Station", day.AddDays(8).AddHours(9), 3, 15,
                "A guided walk covering composition and light. Sold out.", remaining: 0),
            Make(7, "Stand-Up Showcase", EventCategory.Comedy, "Laugh Track Club", day.AddHours(21), 2, 60,
                "Five up-and-coming comics, 15 minutes each."),
            Make(8, "Improv Jam", EventCategory.Comedy, "Black Box Theatre", day.AddDays(4).AddHours(20), 1.5, 40,
                "Audience suggestions drive every scene."),
            Make(9, "Late Night Comedy Hour", EventCategory.Comedy, "Laugh Track Club", day.AddDays(4).AddHours(21), 1, 50,
                "A headliner set to close the week. Overlaps with Improv Jam for conflict testing."),
            Make(10, "Synthwave Night", EventCategory.Concert, "Neon Hall", day.AddDays(2).AddHours(20), 2, 90,
                "Electronic live music with retro sounds."),
            Make(11, "Chamber Music Matinee", EventCategory.Concert, "Arts Centre", day.AddDays(6).AddHours(14), 2, 70,
                "An afternoon chamber ensemble."),
            Make(12, "Folk Stories Live", EventCategory.Concert, "Riverside Stage", day.AddDays(9).AddHours(19), 2, 60,
                "Local folk musicians share songs and stories."),
            Make(13, "Sunset Strings", EventCategory.Concert, "Garden Pavilion", day.AddDays(15).AddHours(18), 2, 55,
                "Strings at sunset in the pavilion."),
            Make(14, "Watercolor Basics", EventCategory.Workshop, "Maker Studio", day.AddDays(2).AddHours(10), 3, 20,
                "Practice washes, colour mixing and simple landscapes."),
            Make(15, "Weekend Robotics Lab", EventCategory.Workshop, "Innovation Hub", day.AddDays(7).AddHours(11), 4, 24,
                "Build and program a small robot."),
            Make(16, "Bread Baking Basics", EventCategory.Workshop, "Community Kitchen", day.AddDays(11).AddHours(9), 3, 16,
                "Learn to make a simple loaf from scratch."),
            Make(17, "Intro to Printmaking", EventCategory.Workshop, "Art Room", day.AddDays(16).AddHours(13), 3, 18,
                "Create a print using beginner techniques."),
            Make(18, "Sketch Comedy Night", EventCategory.Comedy, "Black Box Theatre", day.AddDays(6).AddHours(20), 2, 65,
                "A fast-paced evening of original sketches."),
            Make(19, "Open Mic Laughs", EventCategory.Comedy, "Laugh Track Club", day.AddDays(9).AddHours(20), 2, 45,
                "New and returning comics try fresh material."),
            Make(20, "Comedy Improv Workshop", EventCategory.Comedy, "Black Box Theatre", day.AddDays(12).AddHours(15), 2, 30,
                "Playful audience-led improv exercises."),
            Make(21, "Late Laughs", EventCategory.Comedy, "Laugh Track Club", day.AddDays(17).AddHours(21), 2, 50,
                "A late show with guest comedians.")
        ];
        _nextEventId = _events.Max(e => e.Id) + 1;
        SeedReservation(10, "seed-pending-concert", ReservationStatus.Pending, 2);
        SeedReservation(11, "seed-approved-concert", ReservationStatus.Approved, 2);
        SeedReservation(12, "seed-rejected-concert", ReservationStatus.Rejected, 1);
        SeedReservation(13, "seed-cancelled-concert", ReservationStatus.Cancelled, 1);
        SeedReservation(14, "seed-pending-workshop", ReservationStatus.Pending, 2);
        SeedReservation(15, "seed-approved-workshop", ReservationStatus.Approved, 2);
        SeedReservation(16, "seed-rejected-workshop", ReservationStatus.Rejected, 1);
        SeedReservation(17, "seed-cancelled-workshop", ReservationStatus.Cancelled, 1);
    }

    private static EventDto Make(int id, string title, EventCategory category, string venue,
        DateTime start, double hours, int tickets, string description, int? remaining = null) =>
        new(id, title, category, venue, start, start.AddHours(hours), tickets,
            remaining ?? tickets, description);

    private void SeedReservation(int eventId, string memberId, ReservationStatus status, int quantity)
    {
        var index = _events.FindIndex(e => e.Id == eventId);
        var ev = _events[index];
        if (status is ReservationStatus.Pending or ReservationStatus.Approved)
            _events[index] = ev with { TicketsRemaining = ev.TicketsRemaining - quantity };
        _reservations.Add(new ReservationDto(_nextReservationId++, ev.Id, ev.Title, ev.Venue,
            ev.StartTime, ev.EndTime, memberId, $"{memberId}@example.test", quantity, status, DateTime.UtcNow));
    }

    public IReadOnlyList<EventDto> GetEvents(EventCategory? category, string? search = null,
        DateOnly? from = null, DateOnly? to = null)
    {
        lock (_lock)
            return _events.Where(e => category is null || e.Category == category)
                .Where(e => string.IsNullOrWhiteSpace(search)
                    || e.Title.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)
                    || e.Venue.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
                .Where(e => from is null || DateOnly.FromDateTime(e.StartTime) >= from.Value)
                .Where(e => to is null || DateOnly.FromDateTime(e.StartTime) <= to.Value)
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
            for (var i = 0; i < _reservations.Count; i++)
            {
                if (_reservations[i].EventId == id)
                    _reservations[i] = _reservations[i] with
                    {
                        EventTitle = updated.Title, Venue = updated.Venue,
                        StartTime = updated.StartTime, EndTime = updated.EndTime
                    };
            }
            return ApiResult<EventDto>.Ok(updated);
        }
    }

    public ApiResult<bool> DeleteEvent(int id)
    {
        lock (_lock)
        {
            var index = _events.FindIndex(e => e.Id == id);
            if (index < 0) return ApiResult<bool>.Fail(ApiErrorCodes.NotFound, "That event no longer exists.");
            if (_reservations.Any(r => r.EventId == id
                && (r.Status is ReservationStatus.Pending or ReservationStatus.Approved)))
                return ApiResult<bool>.Fail(ApiErrorCodes.EventHasReservations,
                    "This event has active reservations and cannot be deleted.");

            _reservations.RemoveAll(r => r.EventId == id);
            _events.RemoveAt(index);
            return ApiResult<bool>.Ok(true);
        }
    }

    public ApiResult<ReservationDto> Reserve(string memberId, string memberEmail, CreateReservationRequest r)
    {
        if (r.Quantity is < 1 or > 4)
            return ApiResult<ReservationDto>.Fail(ApiErrorCodes.Validation, "You can reserve between 1 and 4 tickets.");

        lock (_lock)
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
                && (x.Status is ReservationStatus.Pending or ReservationStatus.Approved)
                && x.StartTime < ev.EndTime && ev.StartTime < x.EndTime);
            if (clash is not null)
                return ApiResult<ReservationDto>.Fail(ApiErrorCodes.BookingConflict, clash.EventId == ev.Id
                    ? "You already have a booking for this event."
                    : $"This overlaps with your booking for \"{clash.EventTitle}\".");

            _events[index] = ev with { TicketsRemaining = ev.TicketsRemaining - r.Quantity };
            var reservation = new ReservationDto(_nextReservationId++, ev.Id, ev.Title, ev.Venue,
                ev.StartTime, ev.EndTime, memberId, memberEmail, r.Quantity, ReservationStatus.Pending, DateTime.UtcNow);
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

    public ApiResult<ReservationDto> Approve(int id) => ChangeStatus(id, ReservationStatus.Approved, null);

    public ApiResult<ReservationDto> Reject(int id) => ChangeStatus(id, ReservationStatus.Rejected, null);

    public ApiResult<ReservationDto> Cancel(int id, string memberId) =>
        ChangeStatus(id, ReservationStatus.Cancelled, memberId);

    private ApiResult<ReservationDto> ChangeStatus(int id, ReservationStatus next, string? requesterId)
    {
        lock (_lock)
        {
            var index = _reservations.FindIndex(r => r.Id == id);
            if (index < 0) return ApiResult<ReservationDto>.Fail(ApiErrorCodes.NotFound, "Reservation not found.");
            var reservation = _reservations[index];
            if (requesterId is not null && reservation.MemberId != requesterId)
                return ApiResult<ReservationDto>.Fail(ApiErrorCodes.NotOwner,
                    "You can only cancel your own reservation.");

            var eligible = next == ReservationStatus.Cancelled
                ? reservation.Status is ReservationStatus.Pending or ReservationStatus.Approved
                : reservation.Status == ReservationStatus.Pending;
            if (!eligible)
                return ApiResult<ReservationDto>.Fail(ApiErrorCodes.InvalidStatus,
                    "This reservation cannot change status.");

            if (next == ReservationStatus.Cancelled
                && reservation.StartTime <= DateTime.UtcNow.Add(_cancellationNotice))
                return ApiResult<ReservationDto>.Fail(ApiErrorCodes.CancelTooLate,
                    "This reservation is too close to the event to cancel.");

            if (next is ReservationStatus.Rejected or ReservationStatus.Cancelled)
            {
                var eventIndex = _events.FindIndex(e => e.Id == reservation.EventId);
                var ev = _events[eventIndex];
                if (ev.TicketsRemaining + reservation.Quantity > ev.TotalTickets)
                    throw new InvalidOperationException("Reservation ticket inventory is inconsistent.");
                _events[eventIndex] = ev with { TicketsRemaining = ev.TicketsRemaining + reservation.Quantity };
            }

            var updated = reservation with { Status = next };
            _reservations[index] = updated;
            return ApiResult<ReservationDto>.Ok(updated);
        }
    }

    private static ApiError? Validate(EventUpsertRequest r) =>
        string.IsNullOrWhiteSpace(r.Title) ? new ApiError(ApiErrorCodes.Validation, "Title is required.")
        : r.Title.Trim().Length > 200 ? new ApiError(ApiErrorCodes.Validation, "Title must be 200 characters or fewer.")
        : string.IsNullOrWhiteSpace(r.Venue) ? new ApiError(ApiErrorCodes.Validation, "Venue is required.")
        : r.Venue.Trim().Length > 200 ? new ApiError(ApiErrorCodes.Validation, "Venue must be 200 characters or fewer.")
        : r.Description?.Length > 2000 ? new ApiError(ApiErrorCodes.Validation, "Description must be 2000 characters or fewer.")
        : !Enum.IsDefined(r.Category) ? new ApiError(ApiErrorCodes.Validation, "Unknown category.")
        : r.EndTime <= r.StartTime ? new ApiError(ApiErrorCodes.Validation, "End time must be after start time.")
        : r.TotalTickets < 1 ? new ApiError(ApiErrorCodes.Validation, "An event needs at least 1 ticket.")
        : r.TotalTickets > 100_000 ? new ApiError(ApiErrorCodes.Validation, "An event can't have more than 100,000 tickets.")
        : null;
}

public class FakeEventApiClient(FakeEventStore store, IHttpContextAccessor httpContextAccessor) : IEventApiClient
{
    private ClaimsPrincipal User => httpContextAccessor.HttpContext?.User ?? new ClaimsPrincipal();
    private string MemberId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    private string MemberEmail => User.Identity?.Name ?? "";

    public Task<IReadOnlyList<EventDto>> GetEventsAsync(EventCategory? category = null,
        string? search = null, DateOnly? from = null, DateOnly? to = null) =>
        Task.FromResult(store.GetEvents(category, search, from, to));

    public Task<EventDto?> GetEventAsync(int id) => Task.FromResult(store.GetEvent(id));

    public Task<ApiResult<EventDto>> CreateEventAsync(EventUpsertRequest request) =>
        Task.FromResult(store.CreateEvent(request));

    public Task<ApiResult<EventDto>> UpdateEventAsync(int id, EventUpsertRequest request) =>
        Task.FromResult(store.UpdateEvent(id, request));

    public Task<ApiResult<bool>> DeleteEventAsync(int id) => Task.FromResult(store.DeleteEvent(id));

    public Task<IReadOnlyList<ReservationDto>> GetAllReservationsAsync() =>
        Task.FromResult(store.GetReservations(null));

    public Task<ApiResult<ReservationDto>> ApproveReservationAsync(int id) =>
        Task.FromResult(store.Approve(id));

    public Task<ApiResult<ReservationDto>> RejectReservationAsync(int id) =>
        Task.FromResult(store.Reject(id));

    public Task<ApiResult<ReservationDto>> CreateReservationAsync(CreateReservationRequest request) =>
        Task.FromResult(store.Reserve(MemberId, MemberEmail, request));

    public Task<IReadOnlyList<ReservationDto>> GetMyReservationsAsync() =>
        Task.FromResult(store.GetReservations(MemberId));

    public Task<ApiResult<ReservationDto>> CancelReservationAsync(int id) =>
        Task.FromResult(store.Cancel(id, MemberId));
}
