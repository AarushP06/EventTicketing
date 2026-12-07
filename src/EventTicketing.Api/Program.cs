using System.Text;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using System.Text.Json.Serialization;
using EventTicketing.Api.Data;
using EventTicketing.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// Application Insights is enabled only when a connection is supplied by the host.
var telemetryConnection = config["APPLICATIONINSIGHTS_CONNECTION_STRING"];
if (!string.IsNullOrWhiteSpace(telemetryConnection))
    builder.Services.AddOpenTelemetry().UseAzureMonitor(o => o.ConnectionString = telemetryConnection);

// ---------- Database (events + reservations) ----------
var provider = config["Database:Provider"] ?? "SqlServer";
var connectionString = config.GetConnectionString("EventsConnection");
if (string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException("Connection string 'EventsConnection' is not set.");

builder.Services.AddDbContext<EventTicketingDbContext>(options =>
{
    if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
        options.UseSqlite(connectionString);
    else
        options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure());
});

// ---------- JWT issued by the MVC app ----------
var signingKey = config["Jwt:SigningKey"];
if (string.IsNullOrWhiteSpace(signingKey) || signingKey.Length < 32)
    throw new InvalidOperationException("Jwt:SigningKey must be set and at least 32 characters.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = config["Jwt:Issuer"],
            ValidAudience = config["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            NameClaimType = "sub",
            RoleClaimType = "role",
            ClockSkew = TimeSpan.FromMinutes(1)
        };
    });
builder.Services.AddAuthorization();

// ---------- App services ----------
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<EventService>();
builder.Services.AddScoped<BookingService>();

builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks().AddDbContextCheck<EventTicketingDbContext>();

var app = builder.Build();

await InitializeDatabaseAsync(app);

if (app.Environment.IsDevelopment())
    app.MapOpenApi(); // /openapi/v1.json

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health");

app.Run();

static async Task InitializeDatabaseAsync(WebApplication app)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<EventTicketingDbContext>();
    var config = app.Configuration;

    if (db.Database.IsSqlServer())
    {
        if (config.GetValue("Database:ApplyMigrationsOnStartup", true))
            await db.Database.MigrateAsync();
    }
    else
    {
        // SQLite (tests / quick local runs): migrations are SQL Server-specific, so build from the model.
        await db.Database.EnsureCreatedAsync();
    }

    if (config.GetValue("Database:SeedSampleData", true))
        await SeedData.SeedAsync(db);
}

public partial class Program; // lets the test project use WebApplicationFactory<Program>
