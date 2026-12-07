using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using EventTicketing.Shared;

if (args.Length != 3)
{
    Console.Error.WriteLine("Usage: dotnet run --project tools/EventTicketing.SmokeTests -- <web-url> <api-url> <results-file>");
    return 2;
}

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
json.Converters.Add(new JsonStringEnumConverter());
var checks = new List<SmokeCheck>();
using var api = new HttpClient { BaseAddress = new Uri(args[1].TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(45) };
using var admin = Browser(args[0]);
using var member = Browser(args[0]);

void Check(string name, bool passed)
{
    checks.Add(new(name, passed));
    if (!passed) throw new InvalidOperationException(name);
}

try
{
    Check("API database health", (await api.GetAsync("health")).StatusCode == HttpStatusCode.OK);
    Check("MVC database health", (await admin.GetAsync("health")).StatusCode == HttpStatusCode.OK);
    var initialEvents = await api.GetFromJsonAsync<List<EventDto>>("api/events", json) ?? [];
    Check("Real API returns persisted events", initialEvents.Count > 0);
    Check("Public event page loads", (await member.GetAsync("Events")).StatusCode == HttpStatusCode.OK);
    Check("Anonymous API booking is rejected", (await api.PostAsJsonAsync("api/reservations", new CreateReservationRequest(1, 1), json)).StatusCode == HttpStatusCode.Unauthorized);
    Check("Missing event produces a documented error", (await api.GetAsync("api/events/2147483647")).StatusCode == HttpStatusCode.NotFound);

    using (var request = new HttpRequestMessage(HttpMethod.Post, "api/events"))
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", MemberToken());
        request.Content = JsonContent.Create(new EventUpsertRequest("Unauthorized check", EventCategory.Concert,
            "Test venue", DateTime.Today.AddDays(70), DateTime.Today.AddDays(70).AddHours(1), 1, "Must not be created."), options: json);
        Check("Member token cannot create an event", (await api.SendAsync(request)).StatusCode == HttpStatusCode.Forbidden);
    }

    await SignIn(admin, "admin@eventticketing.test", Secret("SMOKE_ADMIN_PASSWORD"));
    await SignIn(member, "member@eventticketing.test", Secret("SMOKE_MEMBER_PASSWORD"));
    Check("Admin MVC page is accessible", (await admin.GetAsync("Admin/Events")).StatusCode == HttpStatusCode.OK);
    using (var forbidden = await member.GetAsync("Admin/Events"))
        Check("Member is denied the admin MVC page", forbidden.StatusCode == HttpStatusCode.Forbidden
            || forbidden.RequestMessage!.RequestUri!.AbsolutePath.Contains("AccessDenied", StringComparison.OrdinalIgnoreCase));

    // Different runs use different time slots so previous verification bookings do not overlap.
    var start = DateTime.Today.AddDays(60).AddHours(9 + initialEvents.Count * 3);
    var label = "Deployment check " + Guid.NewGuid().ToString("N")[..8];
    await PostForm(admin, "Admin/Events/Create", EventForm(label, start, 1));
    var allEvents = await api.GetFromJsonAsync<List<EventDto>>("api/events", json) ?? [];
    var testEvent = allEvents.SingleOrDefault(e => e.Title == label);
    Check("Admin MVC creates through the real API", testEvent is not null);

    var edit = EventForm(label, start, 1);
    edit["Venue"] = "Deployment verification venue";
    await PostForm(admin, $"Admin/Events/Edit/{testEvent!.Id}", edit);
    var edited = await api.GetFromJsonAsync<EventDto>($"api/events/{testEvent.Id}", json);
    Check("Admin MVC edit is persisted by the API", edited?.Venue == "Deployment verification venue");

    var adminToken = await Token(admin, $"Events/Details/{testEvent.Id}");
    var memberToken = await Token(member, $"Events/Details/{testEvent.Id}");
    await Task.WhenAll(
        Reserve(admin, testEvent.Id, adminToken),
        Reserve(member, testEvent.Id, memberToken));
    var after = await api.GetFromJsonAsync<EventDto>($"api/events/{testEvent.Id}", json);
    var adminBookings = await admin.GetStringAsync("Reservations/Mine");
    var memberBookings = await member.GetStringAsync("Reservations/Mine");
    var adminWon = adminBookings.Contains(label, StringComparison.Ordinal);
    var memberWon = memberBookings.Contains(label, StringComparison.Ordinal);
    Check("Concurrent last-ticket claims have exactly one winner", adminWon != memberWon);
    Check("Concurrent booking leaves zero tickets", after?.TicketsRemaining == 0);
    Check("Admin can view all reservations", (await admin.GetAsync("Admin/Reservations")).StatusCode == HttpStatusCode.OK);

    var overlapLabel = label + " overlap";
    await PostForm(admin, "Admin/Events/Create", EventForm(overlapLabel, start.AddMinutes(30), 2));
    allEvents = await api.GetFromJsonAsync<List<EventDto>>("api/events", json) ?? [];
    var overlap = allEvents.Single(e => e.Title == overlapLabel);
    var winner = adminWon ? admin : member;
    var overlapToken = await Token(winner, $"Events/Details/{overlap.Id}");
    var rejection = await Reserve(winner, overlap.Id, overlapToken);
    Check("Overlap rejection is shown in the MVC page", rejection.Contains("overlaps", StringComparison.OrdinalIgnoreCase));
    var unchanged = await api.GetFromJsonAsync<EventDto>($"api/events/{overlap.Id}", json);
    Check("Rejected overlap does not consume tickets", unchanged?.TicketsRemaining == 2);
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Smoke check stopped: {exception.GetType().Name}: {exception.Message}");
    if (checks.Count == 0 || checks[^1].Passed)
        checks.Add(new("Verification completed without an unexpected exception", false));
}

foreach (var check in checks) Console.WriteLine($"{(check.Passed ? "PASS" : "FAIL")} | {check.Name}");
Console.WriteLine($"Result: {checks.Count(c => c.Passed)}/{checks.Count} checks passed.");
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2]))!);
File.WriteAllText(args[2], JsonSerializer.Serialize(new
{
    verifiedAtUtc = DateTimeOffset.UtcNow,
    webUrl = args[0], apiUrl = args[1], checks,
    note = "Creates two clearly labelled verification events and one booking. No cancellation or deletion is attempted because those endpoints are not implemented."
}, new JsonSerializerOptions { WriteIndented = true }));
return checks.All(c => c.Passed) ? 0 : 1;

static HttpClient Browser(string url) => new(new HttpClientHandler
{
    CookieContainer = new CookieContainer(), AllowAutoRedirect = true
}) { BaseAddress = new Uri(url.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(45) };

static string Secret(string key) => Environment.GetEnvironmentVariable(key)
    ?? throw new InvalidOperationException($"Missing environment variable {key}.");

static async Task<string> Token(HttpClient client, string route)
{
    var page = await client.GetStringAsync(route);
    var match = Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
    if (!match.Success) throw new InvalidOperationException($"No antiforgery token at {route}.");
    return WebUtility.HtmlDecode(match.Groups[1].Value);
}

static async Task SignIn(HttpClient client, string email, string password)
{
    var token = await Token(client, "Identity/Account/Login");
    using var response = await client.PostAsync("Identity/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["__RequestVerificationToken"] = token, ["Input.Email"] = email,
        ["Input.Password"] = password, ["Input.RememberMe"] = "false"
    }));
    if (!response.IsSuccessStatusCode || response.RequestMessage!.RequestUri!.AbsolutePath.Contains("/Login", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("MVC sign-in did not complete.");
}

static Dictionary<string, string> EventForm(string title, DateTime start, int total) => new()
{
    ["Title"] = title, ["Category"] = "Concert", ["Venue"] = "Deployment test venue",
    ["StartTime"] = start.ToString("yyyy-MM-ddTHH:mm"), ["EndTime"] = start.AddHours(2).ToString("yyyy-MM-ddTHH:mm"),
    ["TotalTickets"] = total.ToString(), ["Description"] = "Created by the deployment smoke check."
};

static async Task PostForm(HttpClient client, string route, Dictionary<string, string> fields)
{
    fields["__RequestVerificationToken"] = await Token(client, route);
    using var response = await client.PostAsync(route, new FormUrlEncodedContent(fields));
    response.EnsureSuccessStatusCode();
}

static async Task<string> Reserve(HttpClient client, int eventId, string token)
{
    using var response = await client.PostAsync("Reservations/Create", new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["__RequestVerificationToken"] = token, ["eventId"] = eventId.ToString(), ["quantity"] = "1"
    }));
    response.EnsureSuccessStatusCode();
    return await response.Content.ReadAsStringAsync();
}

static string MemberToken()
{
    static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    var header = Encode(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}"));
    var payload = Encode(JsonSerializer.SerializeToUtf8Bytes(new
    {
        sub = "deployment-authorization-check", email = "deployment-check@eventticketing.test", role = "Member",
        iss = "EventTicketing.Web", aud = "EventTicketing.Api", exp = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds()
    }));
    var data = header + "." + payload;
    var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret("SMOKE_JWT_SIGNING_KEY")), Encoding.UTF8.GetBytes(data));
    return data + "." + Encode(signature);
}

record SmokeCheck(string Name, bool Passed);
