using EventTicketing.Shared;

namespace EventTicketing.Web.Services;

/// <summary>Result of an API call that can be rejected with a readable reason.</summary>
public class ApiResult<T>
{
    public bool Succeeded { get; private init; }
    public T? Value { get; private init; }
    public ApiError? Error { get; private init; }

    public static ApiResult<T> Ok(T value) => new() { Succeeded = true, Value = value };
    public static ApiResult<T> Fail(string code, string message) =>
        new() { Succeeded = false, Error = new ApiError(code, message) };
    public static ApiResult<T> Fail(ApiError error) => new() { Succeeded = false, Error = error };
}

/// <summary>Everything the MVC pages need from the WebAPI. Controllers only talk to this interface.</summary>
public interface IEventApiClient
{
    Task<IReadOnlyList<EventDto>> GetEventsAsync(EventCategory? category = null);
    Task<EventDto?> GetEventAsync(int id);

    // Admin
    Task<ApiResult<EventDto>> CreateEventAsync(EventUpsertRequest request);
    Task<ApiResult<EventDto>> UpdateEventAsync(int id, EventUpsertRequest request);
    Task<IReadOnlyList<ReservationDto>> GetAllReservationsAsync();

    // Member
    Task<ApiResult<ReservationDto>> CreateReservationAsync(CreateReservationRequest request);
    Task<IReadOnlyList<ReservationDto>> GetMyReservationsAsync();
}
