using EventTicketing.Api.Data;
using EventTicketing.Api.Models;
using EventTicketing.Api.Services;
using EventTicketing.Shared;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace EventTicketing.Api.Tests;

public class BookingServiceTests
{
    private static readonly DateTimeOffset Now = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ActiveBookingConflicts_ButRejectedBookingDoesNot()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = NewDatabase(connection);
        var start = Now.UtcDateTime.AddDays(3);
        var first = NewEvent("First", start);
        var second = NewEvent("Second", start.AddHours(1));
        db.Events.AddRange(first, second);
        await db.SaveChangesAsync();
        var bookings = NewService(db);

        var original = await bookings.ReserveAsync("member", "member@test.local",
            new CreateReservationRequest(first.Id, 2));
        Assert.Equal(ReservationStatus.Pending, original.Value!.Status);
        var blocked = await bookings.ReserveAsync("member", "member@test.local",
            new CreateReservationRequest(second.Id, 1));
        Assert.Equal(ApiErrorCodes.BookingConflict, blocked.Error!.Code);

        var rejected = await bookings.RejectAsync(original.Value.Id);
        Assert.Equal(ReservationStatus.Rejected, rejected.Value!.Status);
        Assert.Equal(10, await db.Events.AsNoTracking().Where(e => e.Id == first.Id)
            .Select(e => e.TicketsRemaining).SingleAsync());
        var replacement = await bookings.ReserveAsync("member", "member@test.local",
            new CreateReservationRequest(second.Id, 1));
        Assert.True(replacement.Succeeded);
    }

    [Fact]
    public async Task ApprovedBookingConflicts_AndCanBeCancelledBeforeNoticePeriod()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = NewDatabase(connection);
        var start = Now.UtcDateTime.AddDays(3);
        var first = NewEvent("First", start);
        var second = NewEvent("Second", start.AddHours(1));
        db.Events.AddRange(first, second);
        await db.SaveChangesAsync();
        var bookings = NewService(db);

        var original = await bookings.ReserveAsync("member", "member@test.local",
            new CreateReservationRequest(first.Id, 2));
        var approved = await bookings.ApproveAsync(original.Value!.Id);
        Assert.Equal(ReservationStatus.Approved, approved.Value!.Status);
        var blocked = await bookings.ReserveAsync("member", "member@test.local",
            new CreateReservationRequest(second.Id, 1));
        Assert.Equal(ApiErrorCodes.BookingConflict, blocked.Error!.Code);

        var cancelled = await bookings.CancelAsync(original.Value.Id, "member");
        Assert.Equal(ReservationStatus.Cancelled, cancelled.Value!.Status);
        Assert.Equal(10, await db.Events.AsNoTracking().Where(e => e.Id == first.Id)
            .Select(e => e.TicketsRemaining).SingleAsync());
        Assert.True((await bookings.ReserveAsync("member", "member@test.local",
            new CreateReservationRequest(second.Id, 1))).Succeeded);
    }

    [Fact]
    public async Task CancellationWithinNoticePeriod_KeepsStatusAndTickets()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = NewDatabase(connection);
        var ev = NewEvent("Soon", Now.UtcDateTime.AddHours(12));
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        var bookings = NewService(db);
        var original = await bookings.ReserveAsync("member", "member@test.local",
            new CreateReservationRequest(ev.Id, 2));

        var result = await bookings.CancelAsync(original.Value!.Id, "member");

        Assert.Equal(ApiErrorCodes.CancelTooLate, result.Error!.Code);
        Assert.Equal(ReservationStatus.Pending, await db.Reservations.AsNoTracking()
            .Where(r => r.Id == original.Value.Id).Select(r => r.Status).SingleAsync());
        Assert.Equal(8, await db.Events.AsNoTracking().Where(e => e.Id == ev.Id)
            .Select(e => e.TicketsRemaining).SingleAsync());
    }

    private static EventTicketingDbContext NewDatabase(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<EventTicketingDbContext>()
            .UseSqlite(connection).Options;
        var db = new EventTicketingDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private static BookingService NewService(EventTicketingDbContext db)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Booking:CancellationNoticeHours"] = "24" }).Build();
        return new BookingService(db, new FixedTimeProvider(Now), config);
    }

    private static Event NewEvent(string title, DateTime start) => new()
    {
        Title = title,
        Category = EventCategory.Concert,
        Venue = "Test Venue",
        StartTime = start,
        EndTime = start.AddHours(2),
        TotalTickets = 10,
        TicketsRemaining = 10,
        Description = "Service test."
    };

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
