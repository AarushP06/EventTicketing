# EventTicketing — 420-U54-LA

Team: Aarush Patel (Frontend), Ryan Liautaud (Backend), Noah Bouffard (DevOps & Docs)

```
EventTicketing.sln
src/
  EventTicketing.Shared/   API contract (DTOs) used by both the MVC app and the WebAPI
  EventTicketing.Web/      MVC frontend + ASP.NET Identity sign-in
  EventTicketing.Api/      (Ryan — to be added)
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
