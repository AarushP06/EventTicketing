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
var createdEventIds = new List<int>();
var cleanedUp = false;
using var api = new HttpClient { BaseAddress = new Uri(args[1].TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(45) };
using var admin = Browser(args[0]);
using var member = Browser(args[0]);

void Check(string name, bool passed)
{
    checks.Add(new(name, passed));
    Console.WriteLine($"{(passed ? "PASS" : "FAIL")} | {name}");
    if (!passed) throw new InvalidOperationException(name);
}

try
{
    Check("API database health", (await api.GetAsync("health")).StatusCode == HttpStatusCode.OK);
    Check("MVC database health", (await admin.GetAsync("health")).StatusCode == HttpStatusCode.OK);
    var initialEvents = await api.GetFromJsonAsync<List<EventDto>>("api/events", json) ?? [];
    Check("Real API returns at least twenty persisted events", initialEvents.Count >= 20);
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
    createdEventIds.Add(testEvent!.Id);

    var edit = EventForm(label, start, 1);
    edit["Venue"] = "Deployment verification venue";
    await PostForm(admin, $"Admin/Events/Edit/{testEvent!.Id}", edit);
    var edited = await api.GetFromJsonAsync<EventDto>($"api/events/{testEvent.Id}", json);
    Check("Admin MVC edit is persisted by the API", edited?.Venue == "Deployment verification venue");

    var filter = $"search={Uri.EscapeDataString(label)}&category=Concert&from={start:yyyy-MM-dd}&to={start:yyyy-MM-dd}";
    var filtered = await api.GetFromJsonAsync<List<EventDto>>("api/events?" + filter, json) ?? [];
    Check("API combines title category and inclusive date filters", filtered.Count == 1 && filtered[0].Id == testEvent.Id);
    var filteredPage = await member.GetStringAsync("Events?" + filter);
    Check("MVC filters display the matching API event", filteredPage.Contains($"/Events/Details/{testEvent.Id}", StringComparison.Ordinal)
        && !filteredPage.Contains($"/Events/Details/{initialEvents[0].Id}\"", StringComparison.Ordinal));
    var excluded = await api.GetFromJsonAsync<List<EventDto>>($"api/events?search={Uri.EscapeDataString(label)}&from={start.AddDays(1):yyyy-MM-dd}", json) ?? [];
    Check("Date filtering excludes an event outside the requested range", excluded.Count == 0);
    Check("Month calendar displays the created event", (await member.GetStringAsync($"Events/Calendar?date={start:yyyy-MM-dd}&view=month")).Contains(label, StringComparison.Ordinal));
    Check("Week calendar displays the created event", (await member.GetStringAsync($"Events/Calendar?date={start:yyyy-MM-dd}&view=week")).Contains(label, StringComparison.Ordinal));
    Check("Member token cannot delete an event", await MemberDenied(HttpMethod.Delete, $"api/events/{testEvent.Id}"));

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
    var booking = await ReadBooking(admin, testEvent.Id, label);
    Check("New reservation has Pending status", HasStatus(booking, "Pending"));
    Check("Member token cannot approve a reservation", await MemberDenied(HttpMethod.Post, $"api/reservations/{booking.Id}/approve"));
    Check("Member token cannot reject a reservation", await MemberDenied(HttpMethod.Post, $"api/reservations/{booking.Id}/reject"));

    var overlapLabel = label + " overlap";
    await PostForm(admin, "Admin/Events/Create", EventForm(overlapLabel, start.AddMinutes(30), 2));
    allEvents = await api.GetFromJsonAsync<List<EventDto>>("api/events", json) ?? [];
    var overlap = allEvents.Single(e => e.Title == overlapLabel);
    createdEventIds.Add(overlap.Id);
    var winner = adminWon ? admin : member;
    var overlapToken = await Token(winner, $"Events/Details/{overlap.Id}");
    var rejection = await Reserve(winner, overlap.Id, overlapToken);
    Check("Overlap rejection is shown in the MVC page", rejection.Contains("overlaps", StringComparison.OrdinalIgnoreCase));
    var unchanged = await api.GetFromJsonAsync<EventDto>($"api/events/{overlap.Id}", json);
    Check("Rejected overlap does not consume tickets", unchanged?.TicketsRemaining == 2);

    await PostForm(admin, $"Admin/Events/Delete/{testEvent.Id}", [], "Admin/Events");
    Check("Admin deletion preserves an event with an active booking", (await api.GetAsync($"api/events/{testEvent.Id}")).StatusCode == HttpStatusCode.OK);
    await PostForm(admin, $"Admin/Reservations/Approve/{booking.Id}", [], "Admin/Reservations");
    Check("Admin MVC approval persists Approved status", HasStatus(await ReadBooking(admin, testEvent.Id, label), "Approved"));
    Check("Approval keeps the ticket held", (await api.GetFromJsonAsync<EventDto>($"api/events/{testEvent.Id}", json))?.TicketsRemaining == 0);

    var loser = adminWon ? member : admin;
    var notOwner = await PostForm(loser, $"Reservations/Cancel/{booking.Id}", [], "Reservations/Mine");
    Check("MVC blocks cancellation by another user", notOwner.Contains("only cancel your own", StringComparison.OrdinalIgnoreCase)
        && HasStatus(await ReadBooking(admin, testEvent.Id, label), "Approved"));
    await PostForm(winner, $"Reservations/Cancel/{booking.Id}", [], "Reservations/Mine");
    Check("Owner MVC cancellation persists Cancelled status", HasStatus(await ReadBooking(admin, testEvent.Id, label), "Cancelled"));
    Check("Cancellation returns the held ticket", (await api.GetFromJsonAsync<EventDto>($"api/events/{testEvent.Id}", json))?.TicketsRemaining == 1);
    await PostForm(winner, $"Reservations/Cancel/{booking.Id}", [], "Reservations/Mine");
    Check("Repeated cancellation does not release a second ticket", (await api.GetFromJsonAsync<EventDto>($"api/events/{testEvent.Id}", json))?.TicketsRemaining == 1);

    await Reserve(winner, overlap.Id, await Token(winner, $"Events/Details/{overlap.Id}"));
    var overlapBooking = await ReadBooking(admin, overlap.Id, overlapLabel);
    Check("Cancelled booking no longer blocks an overlapping event", HasStatus(overlapBooking, "Pending"));
    await PostForm(admin, $"Admin/Reservations/Reject/{overlapBooking.Id}", [], "Admin/Reservations");
    Check("Admin MVC rejection persists Rejected status", HasStatus(await ReadBooking(admin, overlap.Id, overlapLabel), "Rejected"));
    Check("Rejection restores ticket availability", (await api.GetFromJsonAsync<EventDto>($"api/events/{overlap.Id}", json))?.TicketsRemaining == 2);

    var nearLabel = label + " cancellation notice";
    await PostForm(admin, "Admin/Events/Create", EventForm(nearLabel, DateTime.UtcNow.AddHours(2), 1));
    allEvents = await api.GetFromJsonAsync<List<EventDto>>("api/events", json) ?? [];
    var near = allEvents.Single(e => e.Title == nearLabel);
    createdEventIds.Add(near.Id);
    await Reserve(winner, near.Id, await Token(winner, $"Events/Details/{near.Id}"));
    var nearBooking = await ReadBooking(admin, near.Id, nearLabel);
    var tooLate = await PostForm(winner, $"Reservations/Cancel/{nearBooking.Id}", [], "Reservations/Mine");
    Check("MVC enforces the cancellation notice rule", tooLate.Contains("too close", StringComparison.OrdinalIgnoreCase)
        && HasStatus(await ReadBooking(admin, near.Id, nearLabel), "Pending"));
    Check("Denied late cancellation leaves the ticket held", (await api.GetFromJsonAsync<EventDto>($"api/events/{near.Id}", json))?.TicketsRemaining == 0);
    await PostForm(admin, $"Admin/Reservations/Reject/{nearBooking.Id}", [], "Admin/Reservations");

    // Only delete the unique verification events created by this run, after releasing their bookings.
    foreach (var id in createdEventIds)
    {
        await PostForm(admin, $"Admin/Events/Delete/{id}", [], "Admin/Events");
        Check($"Admin MVC deletes verification event {id} and its inactive history", (await api.GetAsync($"api/events/{id}")).StatusCode == HttpStatusCode.NotFound);
    }
    var finalEvents = await api.GetFromJsonAsync<List<EventDto>>("api/events", json) ?? [];
    Check("Pre-existing events remain after verification", initialEvents.All(e => finalEvents.Any(f => f.Id == e.Id)));
    cleanedUp = true;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Smoke check stopped: {exception.GetType().Name}: {exception.Message}");
    if (checks.Count == 0 || checks[^1].Passed)
    {
        checks.Add(new("Verification completed without an unexpected exception", false));
        Console.Error.WriteLine("FAIL | Verification completed without an unexpected exception");
    }
}

Console.WriteLine($"Result: {checks.Count(c => c.Passed)}/{checks.Count} checks passed.");
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2]))!);
File.WriteAllText(args[2], JsonSerializer.Serialize(new
{
    verifiedAtUtc = DateTimeOffset.UtcNow,
    webUrl = args[0], apiUrl = args[1], checks, cleanedUp,
    verificationEventIds = createdEventIds,
    note = "Creates three unique verification events, checks their booking lifecycle, then deletes only those events and their inactive reservation history. If verification fails, review verificationEventIds before cleanup."
}, new JsonSerializerOptions { WriteIndented = true }));
return checks.All(c => c.Passed) ? 0 : 1;

async Task<bool> MemberDenied(HttpMethod method, string route)
{
    using var request = new HttpRequestMessage(method, route);
    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", MemberToken());
    using var response = await api.SendAsync(request);
    return response.StatusCode == HttpStatusCode.Forbidden;
}

static async Task<BookingRow> ReadBooking(HttpClient admin, int eventId, string title)
{
    var page = await admin.GetStringAsync($"Admin/Reservations?eventId={eventId}");
    var row = Regex.Matches(page, @"<tr>\s*<td>(\d+)</td>.*?</tr>", RegexOptions.Singleline)
        .Single(r => WebUtility.HtmlDecode(r.Value).Contains(title, StringComparison.Ordinal));
    return new BookingRow(int.Parse(row.Groups[1].Value), row.Value);
}

static bool HasStatus(BookingRow row, string status) =>
    Regex.IsMatch(row.Markup, @">\s*" + Regex.Escape(status) + @"\s*</span>");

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

static async Task<string> PostForm(HttpClient client, string route, Dictionary<string, string> fields, string? tokenPage = null)
{
    fields["__RequestVerificationToken"] = await Token(client, tokenPage ?? route);
    using var response = await client.PostAsync(route, new FormUrlEncodedContent(fields));
    response.EnsureSuccessStatusCode();
    return await response.Content.ReadAsStringAsync();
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
record BookingRow(int Id, string Markup);
