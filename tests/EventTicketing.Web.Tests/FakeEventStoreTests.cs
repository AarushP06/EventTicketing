using EventTicketing.Shared;
using EventTicketing.Web.Services;
using Microsoft.Extensions.Configuration;

namespace EventTicketing.Web.Tests;

public class FakeEventStoreTests
{
    private static FakeEventStore NewStore() => new(new ConfigurationBuilder().Build());

    [Fact]
    public void SeedsMatchExpandedApiExamples()
    {
        var store = NewStore();
        var events = store.GetEvents(null);
        var reservations = store.GetReservations(null);

        Assert.Equal(21, events.Count);
        Assert.Equal(8, reservations.Count);
        Assert.All(Enum.GetValues<EventCategory>(), category =>
            Assert.Equal(7, events.Count(e => e.Category == category)));
        Assert.All(Enum.GetValues<ReservationStatus>(), status =>
            Assert.Equal(2, reservations.Count(r => r.Status == status)));
        Assert.Contains(events, e => e.Title == "Street Photography Walk" && e.TicketsRemaining == 0);
    }

    [Fact]
    public void SearchAndDatesCombineWithCategory()
    {
        var store = NewStore();
        var eventDate = DateOnly.FromDateTime(store.GetEvents(null).Single(e => e.Title == "Synthwave Night").StartTime);

        var events = store.GetEvents(EventCategory.Concert, "NEON", eventDate, eventDate);

        Assert.Equal("Synthwave Night", Assert.Single(events).Title);
    }

    [Fact]
    public void StatusChangesReleaseTicketsAndRemoveOverlap()
    {
        var store = NewStore();
        var first = store.GetEvents(null).Single(e => e.Title == "Improv Jam");
        var second = store.GetEvents(null).Single(e => e.Title == "Late Night Comedy Hour");
        var original = store.Reserve("member", "member@test.local", new CreateReservationRequest(first.Id, 2));
        Assert.True(original.Succeeded);
        Assert.Equal(ApiErrorCodes.BookingConflict,
            store.Reserve("member", "member@test.local", new CreateReservationRequest(second.Id, 1)).Error!.Code);

        var rejected = store.Reject(original.Value!.Id);
        Assert.Equal(ReservationStatus.Rejected, rejected.Value!.Status);
        Assert.Equal(first.TotalTickets, store.GetEvent(first.Id)!.TicketsRemaining);
        Assert.True(store.Reserve("member", "member@test.local",
            new CreateReservationRequest(second.Id, 1)).Succeeded);
        Assert.Equal(ApiErrorCodes.InvalidStatus, store.Reject(original.Value.Id).Error!.Code);
    }

    [Fact]
    public void CancellationChecksOwnershipAndNotice_AndDeleteChecksActiveBookings()
    {
        var store = NewStore();
        var start = DateTime.UtcNow.AddDays(3);
        var ev = store.CreateEvent(new EventUpsertRequest("New Event", EventCategory.Concert,
            "Venue", start, start.AddHours(2), 5, "Description")).Value!;
        var booking = store.Reserve("owner", "owner@test.local", new CreateReservationRequest(ev.Id, 2)).Value!;

        Assert.Equal(ApiErrorCodes.EventHasReservations, store.DeleteEvent(ev.Id).Error!.Code);
        Assert.Equal(ApiErrorCodes.NotOwner, store.Cancel(booking.Id, "other").Error!.Code);
        Assert.Equal(ReservationStatus.Cancelled, store.Cancel(booking.Id, "owner").Value!.Status);
        Assert.Equal(5, store.GetEvent(ev.Id)!.TicketsRemaining);
        Assert.True(store.DeleteEvent(ev.Id).Succeeded);

        var soon = DateTime.UtcNow.AddHours(12);
        var later = store.CreateEvent(new EventUpsertRequest("Soon", EventCategory.Concert,
            "Venue", soon, soon.AddHours(2), 5, "Description")).Value!;
        var lateBooking = store.Reserve("owner", "owner@test.local",
            new CreateReservationRequest(later.Id, 1)).Value!;
        Assert.Equal(ApiErrorCodes.CancelTooLate, store.Cancel(lateBooking.Id, "owner").Error!.Code);
    }
}
