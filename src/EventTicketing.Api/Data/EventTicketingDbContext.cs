using EventTicketing.Api.Models;
using EventTicketing.Shared;
using Microsoft.EntityFrameworkCore;

namespace EventTicketing.Api.Data;

/// <summary>Domain data (events and reservations). Identity data stays in the MVC app's database.</summary>
public class EventTicketingDbContext(DbContextOptions<EventTicketingDbContext> options) : DbContext(options)
{
    public DbSet<Event> Events => Set<Event>();
    public DbSet<Reservation> Reservations => Set<Reservation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Event>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Venue).HasMaxLength(200).IsRequired();
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.StartTime);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Events_TicketsRemaining",
                    "[TicketsRemaining] >= 0 AND [TicketsRemaining] <= [TotalTickets]");
                t.HasCheckConstraint("CK_Events_EndAfterStart", "[EndTime] > [StartTime]");
            });
        });

        modelBuilder.Entity<Reservation>(r =>
        {
            r.Property(x => x.MemberId).HasMaxLength(450).IsRequired();
            r.Property(x => x.MemberEmail).HasMaxLength(256);
            r.Property(x => x.Status).HasConversion<string>().HasMaxLength(20)
                .HasDefaultValue(ReservationStatus.Pending);
            r.HasIndex(x => x.MemberId);
            r.HasOne(x => x.Event)
                .WithMany(e => e.Reservations)
                .HasForeignKey(x => x.EventId)
                .OnDelete(DeleteBehavior.Restrict);
            r.ToTable(t => t.HasCheckConstraint("CK_Reservations_Quantity", "[Quantity] BETWEEN 1 AND 4"));
        });
    }
}
