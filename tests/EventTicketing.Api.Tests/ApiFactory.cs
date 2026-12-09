using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using EventTicketing.Api.Data;
using EventTicketing.Api.Models;
using EventTicketing.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace EventTicketing.Api.Tests;

/// <summary>
/// Runs the real API in memory against a throwaway SQLite file (one per factory, so tests don't
/// share data). Tokens are signed the same way the MVC app's JwtTokenService signs them.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    public const string SigningKey = "test-signing-key-0123456789abcdef-0123456789";
    public const string Issuer = "EventTicketing.Web";
    public const string Audience = "EventTicketing.Api";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"et-api-test-{Guid.NewGuid():N}.db");
    private readonly bool _seed;
    private readonly int? _cancellationNoticeHours;

    public ApiFactory(bool seedSampleData = false, int? cancellationNoticeHours = null)
    {
        _seed = seedSampleData;
        _cancellationNoticeHours = cancellationNoticeHours;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("ConnectionStrings:EventsConnection", $"Data Source={_dbPath};Default Timeout=60");
        builder.UseSetting("Database:SeedSampleData", _seed.ToString());
        builder.UseSetting("Jwt:Issuer", Issuer);
        builder.UseSetting("Jwt:Audience", Audience);
        builder.UseSetting("Jwt:SigningKey", SigningKey);
        if (_cancellationNoticeHours is { } hours)
            builder.UseSetting("Booking:CancellationNoticeHours", hours.ToString());
    }

    public HttpClient Anonymous() => CreateClient();

    public HttpClient Member(string id = "member-1", string? email = null) =>
        WithToken(CreateToken(id, email ?? $"{id}@test.local", "Member"));

    public HttpClient Admin() => WithToken(CreateToken("admin-1", "admin@test.local", "Admin"));

    public HttpClient WithToken(string token)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static string CreateToken(string userId, string email, string? role,
        string signingKey = SigningKey, DateTime? expires = null)
    {
        var claims = new List<Claim> { new("sub", userId), new("email", email) };
        if (role is not null) claims.Add(new Claim("role", role));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = (expires ?? DateTime.UtcNow.AddMinutes(30)).AddHours(-1),
            Expires = expires ?? DateTime.UtcNow.AddMinutes(30),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256)
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    /// <summary>Inserts an event directly into the database and returns its id.</summary>
    public async Task<int> AddEventAsync(string title = "Test Event", DateTime? start = null,
        double hours = 2, int total = 10, int? remaining = null,
        EventCategory category = EventCategory.Concert, string venue = "Test Venue")
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EventTicketingDbContext>();
        var startTime = start ?? new DateTime(2030, 1, 10, 19, 0, 0);
        var ev = new Event
        {
            Title = title,
            Category = category,
            Venue = venue,
            StartTime = startTime,
            EndTime = startTime.AddHours(hours),
            TotalTickets = total,
            TicketsRemaining = remaining ?? total,
            Description = "Created by a test."
        };
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        return ev.Id;
    }

    public async Task<int> TicketsRemainingAsync(int eventId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EventTicketingDbContext>();
        return (await db.Events.FindAsync(eventId))!.TicketsRemaining;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { /* best effort */ }
    }
}
