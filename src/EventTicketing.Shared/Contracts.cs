using System.Text.Json;
using System.Text.Json.Serialization;

namespace EventTicketing.Shared;

// API contract shared by the MVC app (frontend) and the WebAPI (backend).
// Both sides reference this project so request/response shapes always match.
// Endpoints the frontend expects are listed in README.md.

[JsonConverter(typeof(JsonStringEnumConverter<EventCategory>))]
public enum EventCategory
{
    Concert,
    Workshop,
    Comedy
}

[JsonConverter(typeof(JsonStringEnumConverter<ReservationStatus>))]
public enum ReservationStatus
{
    Pending,
    Approved,
    Rejected,
    Cancelled
}

public record EventDto(
    int Id,
    string Title,
    EventCategory Category,
    string Venue,
    DateTime StartTime,
    DateTime EndTime,
    int TotalTickets,
    int TicketsRemaining,
    string Description);

/// <summary>Body for POST /api/events and PUT /api/events/{id} (admin only).</summary>
public record EventUpsertRequest(
    string Title,
    EventCategory Category,
    string Venue,
    DateTime StartTime,
    DateTime EndTime,
    int TotalTickets,
    string Description);

/// <summary>Body for POST /api/reservations.</summary>
public record CreateReservationRequest(int EventId, int Quantity);

public record ReservationDto(
    int Id,
    int EventId,
    string EventTitle,
    string Venue,
    DateTime StartTime,
    DateTime EndTime,
    string MemberId,
    string MemberEmail,
    int Quantity,
    ReservationStatus Status,
    DateTime CreatedAt);

/// <summary>Error body the API returns with 400/404/409 responses.</summary>
public record ApiError(string Code, string Message);

public static class ApiErrorCodes
{
    public const string SoldOut = "SOLD_OUT";
    public const string NotEnoughTickets = "NOT_ENOUGH_TICKETS";
    public const string BookingConflict = "BOOKING_CONFLICT";
    public const string NotFound = "NOT_FOUND";
    public const string Validation = "VALIDATION";
    public const string InvalidStatus = "INVALID_STATUS";
    public const string CancelTooLate = "CANCEL_TOO_LATE";
    public const string NotOwner = "NOT_OWNER";
    public const string EventHasReservations = "EVENT_HAS_RESERVATIONS";
}

public static class ApiJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
