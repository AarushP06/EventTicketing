# EventTicketing - 420-U54-LA

Team: Aarush Patel (frontend), Ryan Liautaud (backend), Noah Bouffard (DevOps and documentation).

MVC calls the separate WebAPI for event and reservation operations. The API uses EF Core and SQL Server. The current frontend keeps Identity in its own context, which conflicts with the final rubric's strict API-only database requirement. See [the team handoff](docs/team-handoff.md) for this and the remaining application features.

## Local setup

Requirements: Docker Desktop with Linux containers, .NET 10 SDK, and PowerShell 7. From the repository root:

```powershell
pwsh ./scripts/Initialize-Local.ps1
docker compose up --build -d
```

The initializer generates an ignored `.env` with random database, JWT, and demo passwords. It preserves an existing file. Do not replace the SQL password while reusing a volume initialized with a different password.

| Service | Address |
|---|---|
| MVC | http://localhost:5080 |
| API | http://localhost:5081/api/events |
| Health | http://localhost:5080/health and http://localhost:5081/health |
| SQL Server for local tools | `localhost,14333` |

The containers use the real API. SQL must become healthy before either app starts. SQL data and MVC cookie-protection keys persist in named volumes.

Demo emails: `admin@eventticketing.test` and `member@eventticketing.test`. Their local passwords are `DEMO_ADMIN_PASSWORD` and `DEMO_MEMBER_PASSWORD` in `.env`. SQL uses `sa` and `SQL_PASSWORD` locally. Do not commit or submit generated credentials.

```powershell
docker compose ps
docker compose logs --tail 80 api web
dotnet test EventTicketing.sln -c Release
pwsh ./scripts/Test-Deployment.ps1
docker compose down
```

`down` keeps the volumes. Only use `docker compose down -v` when intentionally erasing the local databases and cookie keys.

The xUnit suites include API integration tests, focused booking-rule service tests using SQLite, and frontend API-client/fake-store tests. The separate deployment check exercises the real MVC/API/SQL Server path, including filters, calendar pages, sign-in, access restrictions, concurrency, approval, cancellation, rejection, and deletion. It removes its three unique verification events and their inactive reservation history after a successful run. Results go under ignored `artifacts/smoke/`; failed runs record their verification IDs for follow-up.

## Azure deployment

Sign in with Azure CLI and select the intended subscription:

```powershell
az login
az account set --subscription <subscription-id>
pwsh ./scripts/Deploy-Azure.ps1 -ImageTag <unique-release-tag>
```

The script builds and pushes both images, validates/applies `infra/main.bicep`, configures managed identities, permits the apps' SQL outbound addresses, restarts both apps, and checks health. First deployment generates secrets; redeployment reuses the vault secrets. Temporary secure parameters are removed in `finally`.

| Resource | Default name |
|---|---|
| Resource group | `rg-u54-2330241` |
| MVC / API App Service | `u54-2330241-mvc` / `u54-2330241-api` |
| Linux hosting plan | `u54-2330241-plan` |
| Container registry | `u542330241acr` |
| SQL server / database | `u54-2330241-sql` / `u54-2330241-db` |
| Key Vault | `u54-2330241-kv` |
| Application Insights | `u54-2330241-insights` |
| Log Analytics workspace | `u54-2330241-logs` |

`-Location` selects the data/monitoring region (Canada Central). `-AppLocation` selects hosting (West US), because this subscription rejected B1 quota in Canada Central. Actual regions, image tag, and URLs are written to ignored `deployment-result.json`.

Sizing is one B1 plan shared by both apps, Basic ACR, and Basic Azure SQL, with a small log-ingestion cap. Resources consume student credit while provisioned. Review usage and arrange removal after grading; stopping an app does not remove its hosting-plan charges.

Cloud demo passwords can be read by a permitted signed-in user:

```powershell
pwsh ./scripts/Read-DemoCredentials.ps1
pwsh ./scripts/Test-Deployment.ps1 -WebUrl <mvc-url> -ApiUrl <api-url> -VaultName u54-2330241-kv -ResultsFile artifacts/smoke/azure.json
```

Do not screenshot the credential helper's output. The test helper loads secrets without printing them and clears its temporary environment afterward.

## Structure and API

| Folder | Purpose |
|---|---|
| `src/EventTicketing.Web` | MVC, Identity, cookie authentication, API client and JWT creation |
| `src/EventTicketing.Api` | REST endpoints, EF context, booking rules and migrations |
| `src/EventTicketing.Shared` | DTOs, categories and error contract |
| `tests/EventTicketing.Api.Tests` | Existing xUnit integration tests |
| `tests/EventTicketing.Web.Tests` | Fake-store and real HTTP-client tests |
| `tools/EventTicketing.SmokeTests` | Checks against a running deployment |
| `infra`, `scripts`, `docs` | Azure template, operational commands and documentation |

JSON uses camelCase and categories such as `"Concert"`. MVC signs short-lived HS256 tokens with `sub`, `email`, and `role`; its bearer handler attaches them to API calls. Issuer, audience, and signing key must agree in both apps.

| Method | Route | Access | Response |
|---|---|---|---|
| GET | `/api/events?category=&search=&from=&to=` | Public | Event list; search title/venue and inclusive start-date filters (`yyyy-MM-dd`) |
| GET | `/api/events/{id}` | Public | Event or 404 |
| POST | `/api/events` | Admin | 201 event or 400 |
| PUT | `/api/events/{id}` | Admin | Updated event, 400 or 404 |
| DELETE | `/api/events/{id}` | Admin | 204, 404, or 409 if active reservations exist |
| POST | `/api/reservations` | Signed-in user | 201 reservation, 400, 404 or 409 |
| GET | `/api/reservations/mine` | Signed-in user | Own reservations |
| GET | `/api/reservations` | Admin | All reservations |
| POST | `/api/reservations/{id}/approve` | Admin | Updated reservation, 404 or 409 |
| POST | `/api/reservations/{id}/reject` | Admin | Updated reservation, 404 or 409; releases tickets |
| POST | `/api/reservations/{id}/cancel` | Owner | Updated reservation, 403, 404 or 409; releases tickets |

Rejections return an `ApiError`, for example `409 { "code": "BOOKING_CONFLICT", "message": "This overlaps with your booking for another event." }`.

The MVC event calendar is at `/Events/Calendar` with month and week views.

Booking uses a transaction, a per-member SQL application lock, and a conditional ticket update. Admin edits cannot lower capacity below the reserved count. Pending and Approved reservations hold tickets and block overlapping bookings. Rejected and Cancelled reservations release tickets. Cancellation requires the configured `Booking:CancellationNoticeHours` (24 by default) before the event starts. Replacing ticket updates with an unprotected read/check/write would break concurrency protection.

## Monitoring and secrets

`APPLICATIONINSIGHTS_CONNECTION_STRING` enables telemetry in both images. `OTEL_SERVICE_NAME` distinguishes MVC/API. API operation logs include `EventCreated`, `EventUpdated`, `ReservationCreated`, and `ReservationRejected`, without passwords, tokens, or member emails.

Azure settings reference Key Vault for SQL connections, JWT signing material, and demo passwords. App identities have `AcrPull` and `Key Vault Secrets User`; registry admin login is disabled. The SQL firewall uses reported app outbound IPs and the deployment client's IP.

Historical commits contain development-only sample credentials. Current development settings have been cleared, fresh generated values are used for deployment, and shared history has not been rewritten. Never reuse a historical sample as a real credential.

See [deployment and troubleshooting](docs/deployment.md) and [the remaining team requirements](docs/team-handoff.md).

Noah's [report contribution](docs/noah-devops-report.md), [PDF](docs/Noah-Bouffard-DevOps-Contribution.pdf), [demo notes](docs/noah-demo-notes.md), and [release evidence](docs/evidence/2026-12-08/) are included for the team handoff. The December 8 release is `noah-20261208-fec2a8c`, based on the team's `fec2a8c` commit. The updated xUnit suites contain 57 passing tests. Saved release checks document the separate local-container and Azure verification runs.

## AI disclosure

ChatGPT (Codex) assisted Noah with Docker/Azure files, monitoring and deployment integration, verification scripts, troubleshooting, and report preparation. The frontend, API business rules, migrations, and xUnit suites were provided by the team. Team members must review the report and be able to explain the system during the project defense.
