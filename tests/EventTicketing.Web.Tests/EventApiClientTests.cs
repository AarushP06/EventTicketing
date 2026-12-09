using System.Net;
using System.Text.Json;
using EventTicketing.Shared;
using EventTicketing.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace EventTicketing.Web.Tests;

public class EventApiClientTests
{
    [Fact]
    public async Task EventFilters_AreEncodedInTheApiRequest()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("[]")
        });
        var api = NewClient(handler);

        await api.GetEventsAsync(EventCategory.Concert, "Neon & Hall",
            new DateOnly(2030, 2, 10), new DateOnly(2030, 2, 11));

        Assert.Equal(HttpMethod.Get, handler.LastMethod);
        Assert.Equal("/api/events?category=Concert&search=Neon%20%26%20Hall&from=2030-02-10&to=2030-02-11",
            handler.LastUri!.PathAndQuery);
    }

    [Fact]
    public async Task Delete_HandlesNoContentAndApiError()
    {
        var handler = new StubHandler(request => request.RequestUri!.AbsolutePath.EndsWith("/1")
            ? new HttpResponseMessage(HttpStatusCode.NoContent)
            : new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = new StringContent(JsonSerializer.Serialize(
                    new ApiError(ApiErrorCodes.EventHasReservations, "Active bookings."), ApiJson.Options))
            });
        var api = NewClient(handler);

        Assert.True((await api.DeleteEventAsync(1)).Succeeded);
        var conflict = await api.DeleteEventAsync(2);
        Assert.False(conflict.Succeeded);
        Assert.Equal(ApiErrorCodes.EventHasReservations, conflict.Error!.Code);
        Assert.Equal(HttpMethod.Delete, handler.LastMethod);
    }

    private static EventApiClient NewClient(StubHandler handler) => new(
        new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") },
        NullLogger<EventApiClient>.Instance);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public Uri? LastUri { get; private set; }
        public HttpMethod? LastMethod { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            LastMethod = request.Method;
            return Task.FromResult(respond(request));
        }
    }
}
