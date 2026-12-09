using System.Net;
using System.Net.Http.Json;
using EventTicketing.Api.Data;
using EventTicketing.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace EventTicketing.Api.Tests;

public class FeatureApiTests
{
    private static Task<HttpResponseMessage> Reserve(HttpClient client, int eventId, int quantity = 1) =>
        client.PostJsonAsync("/api/reservations", new CreateReservationRequest(eventId, quantity));

    private static Task<HttpResponseMessage> Post(HttpClient client, int id, string action) =>
        client.PostAsync($"/api/reservations/{id}/{action}", null);

    private static async Task AssertError(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var error = await response.ReadAsync<ApiError>();
        Assert.Equal(code, error!.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    [Fact]
    public async Task Search_FiltersTitleAndVenueWithoutCase_AndCombinesDatesAndCategory()
    {
        using var api = new ApiFactory();
        var day = new DateTime(2030, 2, 10, 19, 0, 0);
        var first = await api.AddEventAsync("Jazz Evening", day, category: EventCategory.Concert,
            venue: "Riverside Hall");
        await api.AddEventAsync("Rock Evening", day.AddDays(1), category: EventCategory.Concert,
            venue: "Downtown Hall");
        await api.AddEventAsync("Jazz Workshop", day, category: EventCategory.Workshop,
            venue: "Riverside Studio");

        var byTitle = await api.Anonymous().GetFromJsonAsync<List<EventDto>>(
            "/api/events?search=jAzZ", ApiJson.Options);
        Assert.Equal(2, byTitle!.Count);

        var byVenue = await api.Anonymous().GetFromJsonAsync<List<EventDto>>(
            "/api/events?search=RIVERSIDE", ApiJson.Options);
        Assert.Equal(2, byVenue!.Count);

        var combined = await api.Anonymous().GetFromJsonAsync<List<EventDto>>(
            "/api/events?category=Concert&search=hall&from=2030-02-10&to=2030-02-10", ApiJson.Options);
        Assert.Equal(first, Assert.Single(combined!).Id); // to includes the entire day, not only midnight
    }

    [Fact]
    public async Task Delete_RequiresAdmin_AndReturns204Or404()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync();

        Assert.Equal(HttpStatusCode.Forbidden,
            (await api.Member().DeleteAsync($"/api/events/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await api.Admin().DeleteAsync($"/api/events/{id}")).StatusCode);
        await AssertError(await api.Admin().DeleteAsync($"/api/events/{id}"),
            HttpStatusCode.NotFound, ApiErrorCodes.NotFound);
    }

    [Fact]
    public async Task Delete_RejectsActiveReservations_ButAllowsInactiveHistory()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync(start: DateTime.UtcNow.AddDays(3));
        var created = await (await Reserve(api.Member(), id)).ReadAsync<ReservationDto>();

        await AssertError(await api.Admin().DeleteAsync($"/api/events/{id}"),
            HttpStatusCode.Conflict, ApiErrorCodes.EventHasReservations);

        Assert.Equal(HttpStatusCode.OK, (await Post(api.Admin(), created!.Id, "reject")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await api.Admin().DeleteAsync($"/api/events/{id}")).StatusCode);
        await AssertError(await api.Anonymous().GetAsync($"/api/events/{id}"),
            HttpStatusCode.NotFound, ApiErrorCodes.NotFound);
    }

    [Fact]
    public async Task Approve_OnlyPending_RequiresAdmin_AndKeepsTicketsHeld()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync(start: DateTime.UtcNow.AddDays(3));
        var createdResponse = await Reserve(api.Member(), id, 2);
        var created = await createdResponse.ReadAsync<ReservationDto>();
        Assert.Equal(ReservationStatus.Pending, created!.Status);
        Assert.Contains("\"status\":\"Pending\"", await createdResponse.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(api.Member(), created.Id, "approve")).StatusCode);
        var approved = await Post(api.Admin(), created.Id, "approve");
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal(ReservationStatus.Approved, (await approved.ReadAsync<ReservationDto>())!.Status);
        Assert.Equal(8, await api.TicketsRemainingAsync(id));
        await AssertError(await Post(api.Admin(), created.Id, "approve"),
            HttpStatusCode.Conflict, ApiErrorCodes.InvalidStatus);
        await AssertError(await Post(api.Admin(), created.Id, "reject"),
            HttpStatusCode.Conflict, ApiErrorCodes.InvalidStatus);
    }

    [Fact]
    public async Task Reject_OnlyPending_ReleasesTicketsOnce_AndRequiresAdmin()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync(start: DateTime.UtcNow.AddDays(3));
        var created = await (await Reserve(api.Member(), id, 3)).ReadAsync<ReservationDto>();

        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(api.Member(), created!.Id, "reject")).StatusCode);
        var rejected = await Post(api.Admin(), created.Id, "reject");
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        Assert.Equal(ReservationStatus.Rejected, (await rejected.ReadAsync<ReservationDto>())!.Status);
        Assert.Equal(10, await api.TicketsRemainingAsync(id));
        await AssertError(await Post(api.Admin(), created.Id, "reject"),
            HttpStatusCode.Conflict, ApiErrorCodes.InvalidStatus);
        await AssertError(await Post(api.Admin(), created.Id, "approve"),
            HttpStatusCode.Conflict, ApiErrorCodes.InvalidStatus);
        Assert.Equal(10, await api.TicketsRemainingAsync(id));
    }

    [Fact]
    public async Task Cancel_OwnerOnly_ReleasesTickets_AndRejectsRepeat()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync(start: DateTime.UtcNow.AddDays(3));
        var created = await (await Reserve(api.Member("owner"), id, 2)).ReadAsync<ReservationDto>();

        await AssertError(await Post(api.Member("other"), created!.Id, "cancel"),
            HttpStatusCode.Forbidden, ApiErrorCodes.NotOwner);
        Assert.Equal(8, await api.TicketsRemainingAsync(id));
        var cancelled = await Post(api.Member("owner"), created.Id, "cancel");
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        Assert.Equal(ReservationStatus.Cancelled, (await cancelled.ReadAsync<ReservationDto>())!.Status);
        Assert.Equal(10, await api.TicketsRemainingAsync(id));
        await AssertError(await Post(api.Member("owner"), created.Id, "cancel"),
            HttpStatusCode.Conflict, ApiErrorCodes.InvalidStatus);
        Assert.Equal(10, await api.TicketsRemainingAsync(id));
    }

    [Fact]
    public async Task Cancel_TooLate_UsesConfiguredNoticePeriod()
    {
        using var api = new ApiFactory(cancellationNoticeHours: 48);
        var id = await api.AddEventAsync(start: DateTime.UtcNow.AddHours(36));
        var created = await (await Reserve(api.Member(), id)).ReadAsync<ReservationDto>();

        await AssertError(await Post(api.Member(), created!.Id, "cancel"),
            HttpStatusCode.Conflict, ApiErrorCodes.CancelTooLate);
        Assert.Equal(9, await api.TicketsRemainingAsync(id));
    }

    [Fact]
    public async Task Cancel_ApprovedReservation_ReleasesTickets()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync(start: DateTime.UtcNow.AddDays(3));
        var created = await (await Reserve(api.Member(), id)).ReadAsync<ReservationDto>();
        Assert.Equal(HttpStatusCode.OK, (await Post(api.Admin(), created!.Id, "approve")).StatusCode);

        var cancelled = await Post(api.Member(), created.Id, "cancel");

        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        Assert.Equal(ReservationStatus.Cancelled, (await cancelled.ReadAsync<ReservationDto>())!.Status);
        Assert.Equal(10, await api.TicketsRemainingAsync(id));
    }

    [Fact]
    public async Task ConcurrentCancellation_ReleasesTicketsOnlyOnce()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync(start: DateTime.UtcNow.AddDays(3));
        var member = api.Member();
        var created = await (await Reserve(member, id, 3)).ReadAsync<ReservationDto>();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => Post(member, created!.Id, "cancel")));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK),
            r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Equal(10, await api.TicketsRemainingAsync(id));
    }

    [Theory]
    [InlineData("reject")]
    [InlineData("cancel")]
    public async Task InactiveReservations_DoNotBlockOverlappingBooking(string action)
    {
        using var api = new ApiFactory();
        var start = DateTime.UtcNow.AddDays(3);
        var first = await api.AddEventAsync("First", start, hours: 2);
        var second = await api.AddEventAsync("Second", start.AddHours(1), hours: 2);
        var member = api.Member("same-member");
        var reservation = await (await Reserve(member, first)).ReadAsync<ReservationDto>();
        Assert.Equal(HttpStatusCode.OK,
            (await Post(action == "reject" ? api.Admin() : member, reservation!.Id, action)).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await Reserve(member, second)).StatusCode);
    }

    [Fact]
    public async Task MissingReservation_Returns404ForTransitions()
    {
        using var api = new ApiFactory();
        await AssertError(await Post(api.Admin(), 999, "approve"),
            HttpStatusCode.NotFound, ApiErrorCodes.NotFound);
        await AssertError(await Post(api.Admin(), 999, "reject"),
            HttpStatusCode.NotFound, ApiErrorCodes.NotFound);
        await AssertError(await Post(api.Member(), 999, "cancel"),
            HttpStatusCode.NotFound, ApiErrorCodes.NotFound);
    }

    [Fact]
    public async Task Seed_IsIdempotent_WithTwentyOneEventsAndAllStatuses()
    {
        using var api = new ApiFactory(seedSampleData: true);
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EventTicketingDbContext>();
        var count = await db.Events.CountAsync();
        var reservationCount = await db.Reservations.CountAsync();
        Assert.True(count >= 20);
        Assert.Equal(8, reservationCount);
        Assert.All(Enum.GetValues<ReservationStatus>(), status =>
            Assert.True(db.Reservations.Count(r => r.Status == status) >= 2));
        Assert.All(Enum.GetValues<EventCategory>(), category =>
            Assert.True(db.Events.Count(e => e.Category == category) >= 3));
        Assert.Contains(db.Events, e => e.TicketsRemaining == 0);
        Assert.True(db.Events.Any(e => e.Title == "Improv Jam"));
        Assert.True(db.Events.Any(e => e.Title == "Late Night Comedy Hour"));
        Assert.All(db.Events, e => Assert.True(e.StartTime.Date >= DateTime.Today));

        await SeedData.SeedAsync(db);

        Assert.Equal(count, await db.Events.CountAsync());
        Assert.Equal(reservationCount, await db.Reservations.CountAsync());
    }

    [Fact]
    public async Task Seed_AddsMissingSamplesToAnExistingNineEventDatabase()
    {
        using var api = new ApiFactory();
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EventTicketingDbContext>();
        db.Events.AddRange(SeedData.CreateSampleEvents(DateTime.Today.AddDays(7)).Take(9));
        await db.SaveChangesAsync();

        await SeedData.SeedAsync(db);

        Assert.Equal(21, await db.Events.CountAsync());
        Assert.Equal(8, await db.Reservations.CountAsync());
        await SeedData.SeedAsync(db);
        Assert.Equal(21, await db.Events.CountAsync());
        Assert.Equal(8, await db.Reservations.CountAsync());
    }
}
