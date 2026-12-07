# EventTicketing — 420-U54-LA

Team: Aarush Patel (Frontend), Ryan Liautaud (Backend), Noah Bouffard (DevOps & Docs)

```
EventTicketing.sln
src/
  EventTicketing.Shared/   API contract (DTOs) used by both the MVC app and the WebAPI
  EventTicketing.Web/      MVC frontend + ASP.NET Identity sign-in
  EventTicketing.Api/      WebAPI: events, reservations, booking rules (EF Core + SQL Server)
tests/
  EventTicketing.Api.Tests/  xUnit integration tests for the API (in-memory host + SQLite)
```

## Running the frontend locally (Mac)

1. **Start SQL Server in Docker** (Identity tables live here). On Apple Silicon, turn on
   *Use Rosetta for x86/amd64 emulation* in Docker Desktop settings first.

   ```bash
   docker run -d --name eventticketing-sql -e ACCEPT_EULA=Y \
     -e MSSQL_SA_PASSWORD='DevOnly_Passw0rd!' -p 1433:1433 \
     mcr.microsoft.com/mssql/server:2022-latest
   ```

2. **Create the Identity migration** (first time only):

   ```bash
   dotnet tool install --global dotnet-ef   # if you don't have it
   cd src/EventTicketing.Web
   dotnet ef migrations add InitialIdentity
   ```

3. **Run** `EventTicketing.Web` from Rider (or `dotnet run`). The app applies migrations and
   creates two test accounts on startup:

   | Role   | Email                        | Password     |
   |--------|------------------------------|--------------|
   | Admin  | admin@eventticketing.test    | Admin123!    |
   | Member | member@eventticketing.test   | Member123!   |

### Fake API vs real API

`appsettings.Development.json` has `"Api": { "UseFakeApi": true }`. In that mode the MVC app uses
`FakeEventApiClient`, an in-memory copy of the API with 9 seed events and the same booking rules
(sold out, not enough tickets, overlapping bookings). Data resets on restart.

When the WebAPI is running, set `UseFakeApi` to `false` and point `Api:BaseUrl` at it.

## Running the API locally

1. Use the same SQL Server container as above. The API keeps its data in a separate database,
   `EventTicketing_Events` (connection string `EventsConnection` in
   `src/EventTicketing.Api/appsettings.Development.json`).
2. Run `EventTicketing.Api` (`dotnet run --project src/EventTicketing.Api`). It listens on
   `https://localhost:7201`, applies its EF migrations and inserts 9 sample events (3 per category)
   if the Events table is empty.
3. In `src/EventTicketing.Web/appsettings.Development.json` set `Api:UseFakeApi` to `false`.
   The dev `Jwt:SigningKey` is already the same in both apps.

Useful URLs: `GET /health` (database health check, for Azure), `GET /openapi/v1.json` (Development only).

API settings (App Service configuration / Key Vault in Azure):

| Setting | Notes |
|---------|-------|
| `ConnectionStrings__EventsConnection` | Azure SQL connection string |
| `Jwt__SigningKey` | Same secret as the MVC app, ≥ 32 chars |
| `Jwt__Issuer`, `Jwt__Audience` | Defaults `EventTicketing.Web` / `EventTicketing.Api` |
| `Database__ApplyMigrationsOnStartup` | Default `true` |
| `Database__SeedSampleData` | Default `true`; only seeds an empty table |

New migration: `cd src/EventTicketing.Api && dotnet ef migrations add <Name> -o Data/Migrations`.

### How booking is kept consistent

`BookingService.ReserveAsync` runs in one transaction:

1. Quantity must be 1–4 (`400 VALIDATION`), event must exist (`404 NOT_FOUND`).
2. Takes a per-member SQL Server app lock, then rejects if the member has a reservation whose
   event overlaps this one (`409 BOOKING_CONFLICT`; back-to-back events are fine).
3. Claims tickets with a single conditional statement:
   `UPDATE Events SET TicketsRemaining -= @q WHERE Id = @id AND TicketsRemaining >= @q`.
   If no row changed, someone else got the tickets first (`409 SOLD_OUT` / `NOT_ENOUGH_TICKETS`).
4. Inserts the reservation and commits.

Admin edits use the same idea: one `UPDATE` keeps the reserved count and refuses a total below it.
Database check constraints back this up (`0 <= TicketsRemaining <= TotalTickets`, quantity 1–4).

### Tests

`dotnet test` runs 34 integration tests against the real API pipeline (JWT auth, controllers,
EF Core) using a throwaway SQLite file per test, including concurrent-booking tests for the last
tickets and for a member double-submitting.

Signed-in users without a role can still book (member endpoints only need a valid token), because
accounts created through the Register page don't get the `Member` role. Admin endpoints require
the `Admin` role.

## Pages

| Who    | Page                     | URL                          |
|--------|--------------------------|------------------------------|
| Anyone | Event list + category filter | `/Events`               |
| Anyone | Event details            | `/Events/Details/{id}`       |
| Member | Reserve (POST)           | `/Reservations/Create`       |
| Member | My bookings              | `/Reservations/Mine`         |
| Admin  | Manage events            | `/Admin/Events`              |
| Admin  | Create / edit event      | `/Admin/Events/Create`, `/Admin/Events/Edit/{id}` |
| Admin  | All reservations         | `/Admin/Reservations`        |
| Anyone | Sign in / Register       | `/Identity/Account/Login`, `/Identity/Account/Register` |

## API contract the frontend expects (for Ryan)

All bodies are JSON (camelCase, enums as strings: `"Concert"`, `"Workshop"`, `"Comedy"`).
Types are in `EventTicketing.Shared/Contracts.cs` — reference that project from the API.

| Method | Route                        | Auth   | Body → Response |
|--------|------------------------------|--------|-----------------|
| GET    | `/api/events?category=`      | none   | → `EventDto[]` (sorted by start time) |
| GET    | `/api/events/{id}`           | none   | → `EventDto` or 404 |
| POST   | `/api/events`                | Admin  | `EventUpsertRequest` → 201 `EventDto` |
| PUT    | `/api/events/{id}`           | Admin  | `EventUpsertRequest` → 200 `EventDto` |
| POST   | `/api/reservations`          | Member | `CreateReservationRequest` → 201 `ReservationDto` |
| GET    | `/api/reservations/mine`     | Member | → `ReservationDto[]` |
| GET    | `/api/reservations`          | Admin  | → `ReservationDto[]` |

Rejections should return 400/404/409 with an `ApiError` body, e.g.
`409 { "code": "SOLD_OUT", "message": "Sorry, this event is sold out." }`.
Codes are in `ApiErrorCodes`. The MVC app shows `message` to the user as-is.

Booking rules (same as the fake): quantity 1–4; reject if not enough tickets; reject if the
member already has a reservation whose time overlaps (including the same event); the
availability check and decrement must be atomic. An admin can't lower total tickets below
what's already reserved.

### JWT

The MVC app signs a JWT (HS256) for the signed-in user and sends it as `Authorization: Bearer`.
Claims: `sub` (Identity user id), `email`, `role` (one per role). Config shared by both apps:
`Jwt:Issuer` = `EventTicketing.Web`, `Jwt:Audience` = `EventTicketing.Api`, `Jwt:SigningKey`
(≥ 32 chars; user secrets locally, Key Vault in Azure).

API side:

```csharp
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["Jwt:SigningKey"]!)),
            NameClaimType = "sub",
            RoleClaimType = "role"
        };
    });
```

Then `[Authorize]` / `[Authorize(Roles = "Admin")]` work as usual, and the member id is
`User.FindFirst("sub")!.Value`.
