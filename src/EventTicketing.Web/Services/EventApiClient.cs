using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Globalization;
using EventTicketing.Shared;

namespace EventTicketing.Web.Services;

/// <summary>Real implementation: calls the WebAPI over HTTPS. The JWT is added by BearerTokenHandler.</summary>
public class EventApiClient(HttpClient http, ILogger<EventApiClient> logger) : IEventApiClient
{
    private static readonly JsonSerializerOptions Json = ApiJson.Options;

    public async Task<IReadOnlyList<EventDto>> GetEventsAsync(EventCategory? category = null,
        string? search = null, DateOnly? from = null, DateOnly? to = null)
    {
        var query = new List<string>();
        if (category is not null) query.Add($"category={category}");
        if (!string.IsNullOrWhiteSpace(search)) query.Add($"search={Uri.EscapeDataString(search.Trim())}");
        if (from is not null) query.Add($"from={from.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        if (to is not null) query.Add($"to={to.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        var url = query.Count == 0 ? "api/events" : $"api/events?{string.Join('&', query)}";
        return await http.GetFromJsonAsync<List<EventDto>>(url, Json) ?? [];
    }

    public async Task<EventDto?> GetEventAsync(int id)
    {
        using var response = await http.GetAsync($"api/events/{id}");
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<EventDto>(Json);
    }

    public Task<ApiResult<EventDto>> CreateEventAsync(EventUpsertRequest request) =>
        SendAsync<EventDto>(() => http.PostAsJsonAsync("api/events", request, Json));

    public Task<ApiResult<EventDto>> UpdateEventAsync(int id, EventUpsertRequest request) =>
        SendAsync<EventDto>(() => http.PutAsJsonAsync($"api/events/{id}", request, Json));

    public Task<ApiResult<bool>> DeleteEventAsync(int id) =>
        SendNoContentAsync(() => http.DeleteAsync($"api/events/{id}"));

    public async Task<IReadOnlyList<ReservationDto>> GetAllReservationsAsync() =>
        await http.GetFromJsonAsync<List<ReservationDto>>("api/reservations", Json) ?? [];

    public Task<ApiResult<ReservationDto>> ApproveReservationAsync(int id) =>
        SendAsync<ReservationDto>(() => http.PostAsync($"api/reservations/{id}/approve", null));

    public Task<ApiResult<ReservationDto>> RejectReservationAsync(int id) =>
        SendAsync<ReservationDto>(() => http.PostAsync($"api/reservations/{id}/reject", null));

    public Task<ApiResult<ReservationDto>> CreateReservationAsync(CreateReservationRequest request) =>
        SendAsync<ReservationDto>(() => http.PostAsJsonAsync("api/reservations", request, Json));

    public async Task<IReadOnlyList<ReservationDto>> GetMyReservationsAsync() =>
        await http.GetFromJsonAsync<List<ReservationDto>>("api/reservations/mine", Json) ?? [];

    public Task<ApiResult<ReservationDto>> CancelReservationAsync(int id) =>
        SendAsync<ReservationDto>(() => http.PostAsync($"api/reservations/{id}/cancel", null));

    private async Task<ApiResult<bool>> SendNoContentAsync(Func<Task<HttpResponseMessage>> send)
    {
        HttpResponseMessage response;
        try
        {
            response = await send();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogError(ex, "API request failed");
            return ApiResult<bool>.Fail("API_UNAVAILABLE", "The booking service is not responding. Please try again.");
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NoContent) return ApiResult<bool>.Ok(true);
            if (!response.IsSuccessStatusCode) return ApiResult<bool>.Fail(await ReadErrorAsync(response));
            return ApiResult<bool>.Fail("UNEXPECTED_RESPONSE", "The booking service returned an unexpected response.");
        }
    }

    /// <summary>Sends a write request and turns API rejections (400/404/409) into readable errors.</summary>
    private async Task<ApiResult<T>> SendAsync<T>(Func<Task<HttpResponseMessage>> send)
    {
        HttpResponseMessage response;
        try
        {
            response = await send();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogError(ex, "API request failed");
            return ApiResult<T>.Fail("API_UNAVAILABLE", "The booking service is not responding. Please try again.");
        }

        using (response)
        {
            if (response.IsSuccessStatusCode)
            {
                var value = await response.Content.ReadFromJsonAsync<T>(Json);
                return value is null
                    ? ApiResult<T>.Fail("EMPTY_RESPONSE", "The booking service returned no data.")
                    : ApiResult<T>.Ok(value);
            }

            return ApiResult<T>.Fail(await ReadErrorAsync(response));
        }
    }

    private async Task<ApiError> ReadErrorAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            // Our own ApiError shape: { "code": "...", "message": "..." }
            if (root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
            {
                var code = root.TryGetProperty("code", out var c) ? c.GetString() : null;
                return new ApiError(code ?? response.StatusCode.ToString(), message.GetString()!);
            }

            // ASP.NET ProblemDetails / validation errors: { "title": "...", "errors": { ... } }
            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
            {
                var messages = errors.EnumerateObject()
                    .SelectMany(e => e.Value.EnumerateArray().Select(v => v.GetString()))
                    .Where(m => !string.IsNullOrWhiteSpace(m));
                return new ApiError(ApiErrorCodes.Validation, string.Join(" ", messages));
            }

            if (root.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String)
                return new ApiError(response.StatusCode.ToString(), title.GetString()!);
        }
        catch (JsonException)
        {
            // Not JSON; fall through to the generic message.
        }

        logger.LogWarning("API returned {Status}: {Body}", (int)response.StatusCode, body);
        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => new ApiError("UNAUTHORIZED", "Please sign in again."),
            HttpStatusCode.Forbidden => new ApiError("FORBIDDEN", "You don't have permission to do that."),
            HttpStatusCode.NotFound => new ApiError(ApiErrorCodes.NotFound, "That event no longer exists."),
            _ => new ApiError(response.StatusCode.ToString(), "Something went wrong. Please try again.")
        };
    }
}
