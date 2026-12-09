using System.Net;
using System.Net.Http.Json;
using EventTicketing.Shared;

namespace EventTicketing.Api.Tests;

public class EventsApiTests
{
    private static EventUpsertRequest NewEvent(int total = 50, DateTime? start = null)
    {
        var s = start ?? new DateTime(2030, 3, 1, 18, 0, 0);
        return new EventUpsertRequest("Spring Concert", EventCategory.Concert, "Main Hall", s, s.AddHours(2),
            total, "A test event.");
    }

    [Fact]
    public async Task GetEvents_ReturnsSeededEvents_SortedByStartTime()
    {
        using var api = new ApiFactory(seedSampleData: true);

        var events = await api.Anonymous().GetFromJsonAsync<List<EventDto>>("/api/events", ApiJson.Options);

        Assert.NotNull(events);
        Assert.True(events.Count >= 20);
        Assert.Equal(events.OrderBy(e => e.StartTime).Select(e => e.Id), events.Select(e => e.Id));
        Assert.All(Enum.GetValues<EventCategory>(), c => Assert.Contains(events, e => e.Category == c));
    }

    [Fact]
    public async Task GetEvents_FiltersByCategory()
    {
        using var api = new ApiFactory(seedSampleData: true);

        var events = await api.Anonymous().GetFromJsonAsync<List<EventDto>>("/api/events?category=Comedy", ApiJson.Options);

        Assert.NotNull(events);
        Assert.Equal(7, events.Count);
        Assert.All(events, e => Assert.Equal(EventCategory.Comedy, e.Category));
    }

    [Fact]
    public async Task GetEvents_SerializesCategoryAsString()
    {
        using var api = new ApiFactory();
        await api.AddEventAsync(category: EventCategory.Workshop);

        var json = await api.Anonymous().GetStringAsync("/api/events");

        Assert.Contains("\"category\":\"Workshop\"", json);
    }

    [Fact]
    public async Task GetEvent_UnknownId_Returns404WithApiError()
    {
        using var api = new ApiFactory();

        var response = await api.Anonymous().GetAsync("/api/events/999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var error = await response.ReadAsync<ApiError>();
        Assert.Equal(ApiErrorCodes.NotFound, error!.Code);
    }

    [Fact]
    public async Task CreateEvent_WithoutToken_Returns401()
    {
        using var api = new ApiFactory();

        var response = await api.Anonymous().PostJsonAsync("/api/events", NewEvent());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreateEvent_AsMember_Returns403()
    {
        using var api = new ApiFactory();

        var response = await api.Member().PostJsonAsync("/api/events", NewEvent());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task CreateEvent_WithTokenSignedByWrongKey_Returns401()
    {
        using var api = new ApiFactory();
        var forged = ApiFactory.CreateToken("admin-1", "admin@test.local", "Admin",
            signingKey: "some-other-key-that-is-long-enough-0123456789");

        var response = await api.WithToken(forged).PostJsonAsync("/api/events", NewEvent());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreateEvent_WithExpiredToken_Returns401()
    {
        using var api = new ApiFactory();
        var expired = ApiFactory.CreateToken("admin-1", "admin@test.local", "Admin",
            expires: DateTime.UtcNow.AddMinutes(-10));

        var response = await api.WithToken(expired).PostJsonAsync("/api/events", NewEvent());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreateEvent_AsAdmin_Returns201WithAllTicketsAvailable()
    {
        using var api = new ApiFactory();

        var response = await api.Admin().PostJsonAsync("/api/events", NewEvent(total: 50));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.ReadAsync<EventDto>();
        Assert.Equal("Spring Concert", created!.Title);
        Assert.Equal(50, created.TicketsRemaining);
        Assert.EndsWith($"/api/events/{created.Id}", response.Headers.Location!.ToString());
    }

    [Theory]
    [InlineData("", "Main Hall", 2, 10)]   // missing title
    [InlineData("Show", "", 2, 10)]        // missing venue
    [InlineData("Show", "Main Hall", 0, 10)] // end == start
    [InlineData("Show", "Main Hall", 2, 0)]  // no tickets
    public async Task CreateEvent_InvalidRequest_Returns400Validation(string title, string venue, int hours, int total)
    {
        using var api = new ApiFactory();
        var start = new DateTime(2030, 3, 1, 18, 0, 0);
        var request = new EventUpsertRequest(title, EventCategory.Comedy, venue, start, start.AddHours(hours), total, "");

        var response = await api.Admin().PostJsonAsync("/api/events", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.ReadAsync<ApiError>();
        Assert.Equal(ApiErrorCodes.Validation, error!.Code);
    }

    [Fact]
    public async Task UpdateEvent_KeepsReservedTicketsWhenTotalChanges()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync(total: 10, remaining: 6); // 4 already reserved

        var response = await api.Admin().PutJsonAsync($"/api/events/{id}", NewEvent(total: 20));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.ReadAsync<EventDto>();
        Assert.Equal("Spring Concert", updated!.Title);
        Assert.Equal(20, updated.TotalTickets);
        Assert.Equal(16, updated.TicketsRemaining);
    }

    [Fact]
    public async Task UpdateEvent_TotalBelowReserved_Returns400()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync(total: 10, remaining: 4); // 6 reserved

        var response = await api.Admin().PutJsonAsync($"/api/events/{id}", NewEvent(total: 5));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.ReadAsync<ApiError>();
        Assert.Contains("6 already reserved", error!.Message);
        Assert.Equal(4, await api.TicketsRemainingAsync(id));
    }

    [Fact]
    public async Task UpdateEvent_UnknownId_Returns404()
    {
        using var api = new ApiFactory();

        var response = await api.Admin().PutJsonAsync("/api/events/999", NewEvent());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Health_ReturnsHealthy()
    {
        using var api = new ApiFactory();

        var body = await api.Anonymous().GetStringAsync("/health");

        Assert.Equal("Healthy", body);
    }
}
