using EventTicketing.Api.Data;
using EventTicketing.Api.Models;
using EventTicketing.Shared;
using Microsoft.EntityFrameworkCore;

namespace EventTicketing.Api.Services;

/// <summary>
/// Reservation rules: 1–4 tickets, enough tickets left, and no overlap with the member's other
/// bookings (the same event counts as an overlap). Tickets are claimed with a conditional UPDATE
/// so two members can never both get the last ticket.
/// </summary>
public class BookingService(EventTicketingDbContext db, TimeProvider clock, IConfiguration config)
{
    public const int MinQuantity = 1;
    public const int MaxQuantity = 4;
    private readonly TimeSpan _cancellationNotice =
        TimeSpan.FromHours(config.GetValue("Booking:CancellationNoticeHours", 24));

    public async Task<ServiceResult<ReservationDto>> ReserveAsync(
        string memberId, string memberEmail, CreateReservationRequest request)
    {
        if (request.Quantity is < MinQuantity or > MaxQuantity)
            return ServiceResult<ReservationDto>.Invalid(
                $"You can reserve between {MinQuantity} and {MaxQuantity} tickets.");

        // SQL Server is configured to retry transient failures; a manual transaction must then run
        // inside the execution strategy so the whole booking is retried as one unit.
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(() => ReserveOnceAsync(memberId, memberEmail, request));
    }

    private async Task<ServiceResult<ReservationDto>> ReserveOnceAsync(
        string memberId, string memberEmail, CreateReservationRequest request)
    {
        db.ChangeTracker.Clear(); // a retried attempt starts clean

        await using var transaction = await db.Database.BeginTransactionAsync();
        await LockMemberAsync(memberId);

        var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == request.EventId);
        if (ev is null) return ServiceResult<ReservationDto>.NotFound();

        if (ev.TicketsRemaining == 0) return SoldOut();
        if (ev.TicketsRemaining < request.Quantity) return NotEnough(ev.TicketsRemaining);

        // Overlap uses the events' current times, so an admin moving an event is respected.
        var clash = await db.Reservations.AsNoTracking()
            .Where(r => r.MemberId == memberId
                && (r.Status == ReservationStatus.Pending || r.Status == ReservationStatus.Approved)
                && r.Event.StartTime < ev.EndTime
                && ev.StartTime < r.Event.EndTime)
            .Select(r => new { r.EventId, r.Event.Title })
            .FirstOrDefaultAsync();
        if (clash is not null)
            return ServiceResult<ReservationDto>.Fail(FailureKind.Conflict, ApiErrorCodes.BookingConflict,
                clash.EventId == ev.Id
                    ? "You already have a booking for this event."
                    : $"This overlaps with your booking for \"{clash.Title}\".");

        // Atomic check-and-decrement: succeeds only if the tickets are still there right now.
        var quantity = request.Quantity;
        var claimed = await db.Events
            .Where(e => e.Id == ev.Id && e.TicketsRemaining >= quantity)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.TicketsRemaining, e => e.TicketsRemaining - quantity));

        if (claimed == 0)
        {
            var remaining = await db.Events.Where(e => e.Id == ev.Id)
                .Select(e => (int?)e.TicketsRemaining).FirstOrDefaultAsync();
            return remaining switch
            {
                null => ServiceResult<ReservationDto>.NotFound(),
                0 => SoldOut(),
                _ => NotEnough(remaining.Value)
            };
        }

        var reservation = new Reservation
        {
            EventId = ev.Id,
            MemberId = memberId,
            MemberEmail = memberEmail,
            Quantity = quantity,
            Status = ReservationStatus.Pending,
            CreatedAt = clock.GetUtcNow().UtcDateTime
        };
        db.Reservations.Add(reservation);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        ev.TicketsRemaining -= quantity;
        reservation.Event = ev;
        return ServiceResult<ReservationDto>.Ok(reservation.ToDto());
    }

    public async Task<List<ReservationDto>> GetReservationsAsync(string? memberId)
    {
        var query = db.Reservations.AsNoTracking().Include(r => r.Event).AsQueryable();
        if (memberId is not null)
            query = query.Where(r => r.MemberId == memberId);

        var reservations = await query.OrderBy(r => r.Event.StartTime).ThenBy(r => r.Id).ToListAsync();
        return reservations.Select(r => r.ToDto()).ToList();
    }

    public Task<ServiceResult<ReservationDto>> ApproveAsync(int id) =>
        ChangeStatusAsync(id, ReservationStatus.Approved, null);

    public Task<ServiceResult<ReservationDto>> RejectAsync(int id) =>
        ChangeStatusAsync(id, ReservationStatus.Rejected, null);

    public Task<ServiceResult<ReservationDto>> CancelAsync(int id, string memberId) =>
        ChangeStatusAsync(id, ReservationStatus.Cancelled, memberId);

    private async Task<ServiceResult<ReservationDto>> ChangeStatusAsync(
        int id, ReservationStatus next, string? requesterId)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync();

            var reservation = await db.Reservations.AsNoTracking().Include(r => r.Event)
                .FirstOrDefaultAsync(r => r.Id == id);
            if (reservation is null) return ServiceResult<ReservationDto>.NotFound("Reservation not found.");
            if (requesterId is not null && reservation.MemberId != requesterId)
                return ServiceResult<ReservationDto>.Fail(FailureKind.Forbidden, ApiErrorCodes.NotOwner,
                    "You can only cancel your own reservation.");

            await LockMemberAsync(reservation.MemberId);
            // Keep the event stable while checking its start time and changing ticket inventory.
            var locked = await db.Events.Where(e => e.Id == reservation.EventId)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.TicketsRemaining, e => e.TicketsRemaining));
            if (locked == 0) return ServiceResult<ReservationDto>.NotFound();

            reservation = await db.Reservations.AsNoTracking().Include(r => r.Event)
                .FirstOrDefaultAsync(r => r.Id == id);
            if (reservation is null) return ServiceResult<ReservationDto>.NotFound("Reservation not found.");

            var eligible = next == ReservationStatus.Cancelled
                ? reservation.Status is ReservationStatus.Pending or ReservationStatus.Approved
                : reservation.Status == ReservationStatus.Pending;
            if (!eligible)
                return InvalidStatus();

            if (next == ReservationStatus.Cancelled
                && reservation.Event.StartTime <= clock.GetUtcNow().UtcDateTime.Add(_cancellationNotice))
                return ServiceResult<ReservationDto>.Fail(FailureKind.Conflict, ApiErrorCodes.CancelTooLate,
                    "This reservation is too close to the event to cancel.");

            var candidates = db.Reservations.Where(r => r.Id == id);
            candidates = next == ReservationStatus.Cancelled
                ? candidates.Where(r => r.Status == ReservationStatus.Pending || r.Status == ReservationStatus.Approved)
                : candidates.Where(r => r.Status == ReservationStatus.Pending);
            var changed = await candidates.ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, next));
            if (changed == 0) return InvalidStatus();

            if (next is ReservationStatus.Rejected or ReservationStatus.Cancelled)
            {
                var quantity = reservation.Quantity;
                var released = await db.Events.Where(e => e.Id == reservation.EventId
                        && e.TicketsRemaining <= e.TotalTickets - quantity)
                    .ExecuteUpdateAsync(s => s.SetProperty(e => e.TicketsRemaining,
                        e => e.TicketsRemaining + quantity));
                if (released != 1)
                    throw new InvalidOperationException("Reservation ticket inventory is inconsistent.");
            }

            await transaction.CommitAsync();
            return ServiceResult<ReservationDto>.Ok(reservation.ToDto() with { Status = next });
        });
    }

    private static ServiceResult<ReservationDto> InvalidStatus() =>
        ServiceResult<ReservationDto>.Fail(FailureKind.Conflict, ApiErrorCodes.InvalidStatus,
            "This reservation cannot change status.");

    /// <summary>
    /// Serializes bookings by the same member so two simultaneous requests can't both pass the
    /// overlap check. On SQL Server this is an application lock released when the transaction ends.
    /// (SQLite, used by the tests, already allows only one write transaction at a time.)
    /// </summary>
    private async Task LockMemberAsync(string memberId)
    {
        if (!db.Database.IsSqlServer()) return;

        var resource = $"booking:{memberId}";
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"EXEC sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000");
    }

    private static ServiceResult<ReservationDto> SoldOut() =>
        ServiceResult<ReservationDto>.Fail(FailureKind.Conflict, ApiErrorCodes.SoldOut,
            "Sorry, this event is sold out.");

    private static ServiceResult<ReservationDto> NotEnough(int remaining) =>
        ServiceResult<ReservationDto>.Fail(FailureKind.Conflict, ApiErrorCodes.NotEnoughTickets,
            $"Only {remaining} ticket(s) left for this event.");
}
