using Azure.Monitor.OpenTelemetry.AspNetCore;
using EventTicketing.Web.Data;
using EventTicketing.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var telemetryConnection = builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"];
if (!string.IsNullOrWhiteSpace(telemetryConnection))
    builder.Services.AddOpenTelemetry().UseAzureMonitor(o => o.ConnectionString = telemetryConnection);

var keysDirectory = builder.Configuration["DataProtection:KeysDirectory"];
if (!string.IsNullOrWhiteSpace(keysDirectory))
{
    Directory.CreateDirectory(keysDirectory);
    builder.Services.AddDataProtection()
        .SetApplicationName("EventTicketing.Web")
        .PersistKeysToFileSystem(new DirectoryInfo(keysDirectory));
}

// ---------- Identity (sign-in lives in the MVC app) ----------
var connectionString = builder.Configuration.GetConnectionString("IdentityConnection")
    ?? throw new InvalidOperationException("Connection string 'IdentityConnection' not found.");

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure()));

builder.Services
    .AddDefaultIdentity<IdentityUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;
        options.Password.RequireNonAlphanumeric = false;
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Identity/Account/Login";
    options.AccessDeniedPath = "/Identity/Account/AccessDenied";
});

// ---------- Calling the WebAPI ----------
builder.Services.Configure<ApiOptions>(builder.Configuration.GetSection(ApiOptions.SectionName));
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<JwtTokenService>();

var apiOptions = builder.Configuration.GetSection(ApiOptions.SectionName).Get<ApiOptions>() ?? new ApiOptions();
if (apiOptions.UseFakeApi)
{
    // In-memory stand-in so the frontend works before the real API exists.
    builder.Services.AddSingleton<FakeEventStore>();
    builder.Services.AddScoped<IEventApiClient, FakeEventApiClient>();
}
else
{
    builder.Services.AddTransient<BearerTokenHandler>();
    builder.Services
        .AddHttpClient<IEventApiClient, EventApiClient>(client =>
        {
            client.BaseAddress = new Uri(apiOptions.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(15);
        })
        .AddHttpMessageHandler<BearerTokenHandler>();
}

builder.Services.AddControllersWithViews();
builder.Services.AddRazorPages(); // Identity's built-in login/register pages
builder.Services.AddHealthChecks().AddDbContextCheck<ApplicationDbContext>();

var app = builder.Build();

await IdentitySeeder.SeedAsync(app.Services, app.Configuration);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Events}/{action=Index}/{id?}");
app.MapRazorPages();
app.MapHealthChecks("/health");

app.Run();
