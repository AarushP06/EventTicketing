using System.Net;
using System.Net.Http.Json;
using EventTicketing.Shared;

namespace EventTicketing.Api.Tests;

public class ReservationsApiTests
{
    private static readonly DateTime Evening = new(2030, 5, 1, 19, 0, 0);

    private static Task<HttpResponseMessage> Reserve(HttpClient client, int eventId, int quantity = 1) =>
        client.PostJsonAsync("/api/reservations", new CreateReservationRequest(eventId, quantity));

    private static async Task<ApiError> AssertRejected(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var error = await response.ReadAsync<ApiError>();
        Assert.Equal(code, error!.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
        return error;
    }

    [Fact]
    public async Task Reserve_Succeeds_AndDecrementsAvailability()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync("Indie Night", total: 10);

        var response = await Reserve(api.Member("m1", "m1@test.local"), id, quantity: 3);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var reservation = await response.ReadAsync<ReservationDto>();
        Assert.Equal(id, reservation!.EventId);
        Assert.Equal("Indie Night", reservation.EventTitle);
        Assert.Equal("m1", reservation.MemberId);
        Assert.Equal("m1@test.local", reservation.MemberEmail);
        Assert.Equal(3, reservation.Quantity);
        Assert.Equal(7, await api.TicketsRemainingAsync(id));
    }

    [Fact]
    public async Task Reserve_WithoutToken_Returns401()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync();

        var response = await Reserve(api.Anonymous(), id);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(-1)]
    public async Task Reserve_QuantityOutOfRange_Returns400(int quantity)
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync();

        var response = await Reserve(api.Member(), id, quantity);

        await AssertRejected(response, HttpStatusCode.BadRequest, ApiErrorCodes.Validation);
        Assert.Equal(10, await api.TicketsRemainingAsync(id));
    }

    [Fact]
    public async Task Reserve_UnknownEvent_Returns404()
    {
        using var api = new ApiFactory();

        var response = await Reserve(api.Member(), 999);

        await AssertRejected(response, HttpStatusCode.NotFound, ApiErrorCodes.NotFound);
    }

    [Fact]
    public async Task Reserve_SoldOutEvent_Returns409SoldOut()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync(total: 5, remaining: 0);

        var response = await Reserve(api.Member(), id);

        await AssertRejected(response, HttpStatusCode.Conflict, ApiErrorCodes.SoldOut);
    }

    [Fact]
    public async Task Reserve_MoreThanRemaining_Returns409NotEnoughTickets()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync(total: 5, remaining: 2);

        var response = await Reserve(api.Member(), id, quantity: 3);

        await AssertRejected(response, HttpStatusCode.Conflict, ApiErrorCodes.NotEnoughTickets);
        Assert.Equal(2, await api.TicketsRemainingAsync(id));
    }

    [Fact]
    public async Task Reserve_SameEventTwice_Returns409Conflict()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync();
        var member = api.Member("m1");
        Assert.Equal(HttpStatusCode.Created, (await Reserve(member, id)).StatusCode);

        var second = await Reserve(member, id);

        await AssertRejected(second, HttpStatusCode.Conflict, ApiErrorCodes.BookingConflict);
        Assert.Equal(9, await api.TicketsRemainingAsync(id));
    }

    [Fact]
    public async Task Reserve_OverlappingEvent_Returns409Conflict()
    {
        using var api = new ApiFactory();
        var improv = await api.AddEventAsync("Improv Jam", Evening, hours: 1.5);         // 19:00–20:30
        var lateShow = await api.AddEventAsync("Late Show", Evening.AddHours(1), hours: 1); // 20:00–21:00
        var member = api.Member("m1");
        Assert.Equal(HttpStatusCode.Created, (await Reserve(member, improv)).StatusCode);

        var response = await Reserve(member, lateShow);

        var error = await AssertRejected(response, HttpStatusCode.Conflict, ApiErrorCodes.BookingConflict);
        Assert.Contains("Improv Jam", error.Message);
    }

    [Fact]
    public async Task Reserve_BackToBackEvents_IsNotAConflict()
    {
        using var api = new ApiFactory();
        var first = await api.AddEventAsync("First", Evening, hours: 1);               // 19:00–20:00
        var second = await api.AddEventAsync("Second", Evening.AddHours(1), hours: 1); // 20:00–21:00
        var member = api.Member("m1");

        Assert.Equal(HttpStatusCode.Created, (await Reserve(member, first)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Reserve(member, second)).StatusCode);
    }

    [Fact]
    public async Task Reserve_OverlapOnlyAppliesToTheSameMember()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync();

        Assert.Equal(HttpStatusCode.Created, (await Reserve(api.Member("m1"), id)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Reserve(api.Member("m2"), id)).StatusCode);
        Assert.Equal(8, await api.TicketsRemainingAsync(id));
    }

    [Fact]
    public async Task Reserve_ConcurrentRequestsForLastTickets_NeverOversells()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync(total: 50, remaining: 3);

        // 20 different members race for the last 3 tickets.
        var responses = await Task.WhenAll(Enumerable.Range(1, 20)
            .Select(i => Reserve(api.Member($"racer-{i}"), id)));

        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created),
            r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Equal(0, await api.TicketsRemainingAsync(id));
    }

    [Fact]
    public async Task Reserve_ConcurrentRequestsBySameMember_OnlyOneSucceeds()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync(total: 100);
        var member = api.Member("double-clicker");

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Reserve(member, id)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(99, await api.TicketsRemainingAsync(id));
    }

    [Fact]
    public async Task Mine_ReturnsOnlyTheCallersReservations()
    {
        using var api = new ApiFactory();
        var a = await api.AddEventAsync("A", Evening);
        var b = await api.AddEventAsync("B", Evening.AddDays(1));
        await Reserve(api.Member("m1"), a);
        await Reserve(api.Member("m1"), b);
        await Reserve(api.Member("m2"), a);

        var mine = await api.Member("m1").GetFromJsonAsync<List<ReservationDto>>("/api/reservations/mine", ApiJson.Options);

        Assert.NotNull(mine);
        Assert.Equal(["A", "B"], mine.Select(r => r.EventTitle));
        Assert.All(mine, r => Assert.Equal("m1", r.MemberId));
    }

    [Fact]
    public async Task GetAll_AsMember_Returns403()
    {
        using var api = new ApiFactory();

        var response = await api.Member().GetAsync("/api/reservations");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetAll_AsAdmin_ReturnsEveryonesReservations()
    {
        using var api = new ApiFactory();
        var id = await api.AddEventAsync();
        await Reserve(api.Member("m1"), id);
        await Reserve(api.Member("m2"), id, quantity: 2);

        var all = await api.Admin().GetFromJsonAsync<List<ReservationDto>>("/api/reservations", ApiJson.Options);

        Assert.NotNull(all);
        Assert.Equal(2, all.Count);
        Assert.Equal(["m1", "m2"], all.Select(r => r.MemberId).Order());
    }
}
