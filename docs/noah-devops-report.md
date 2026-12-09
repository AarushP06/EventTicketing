# EventTicketing: DevOps and Deployment

**Noah Bouffard - 2431848**  
**420-U54-LA | 8 December 2026**

This is my deployment and operations contribution for the team report. It documents the current release and the checks performed on it. The team still needs to combine it with the frontend, backend, and data-model sections for the final report.

## 1. Deployment overview

EventTicketing runs as two Linux containers on Azure App Service. The MVC application handles the website and sign-in. It calls the WebAPI for event and reservation operations. The API stores those records in Azure SQL. The current MVC application also connects to SQL for Identity; this is a known issue against the rubric's strict requirement that MVC contain no database access.

The deployed release is `noah-20261208-fec2a8c`, based on the team's merged `fec2a8c` commit. It includes Aarush's new booking lifecycle, filters, calendar, and expanded seed data. Both applications use .NET 10, and the resource names follow the team proposal.

| Resource | Name and location |
|---|---|
| Resource group | `rg-u54-2330241`, Canada Central |
| MVC App Service | `u54-2330241-mvc`, West US |
| API App Service | `u54-2330241-api`, West US |
| Shared Linux plan | `u54-2330241-plan`, Basic B1, West US |
| Container registry | `u542330241acr`, Basic, Canada Central |
| SQL server / database | `u54-2330241-sql` / `u54-2330241-db`, Basic, Canada Central |
| Key Vault | `u54-2330241-kv`, Canada Central |
| Application Insights | `u54-2330241-insights`, Canada Central |
| Log Analytics | `u54-2330241-logs`, Canada Central |

The initial Canada Central hosting validation failed because this subscription had no B1 quota there. Moving the App Service plan and applications to West US resolved that deployment issue. The database and monitoring resources remain in Canada Central. This adds a cross-region connection, which is acceptable for the course demo but should be reconsidered for a larger deployment.

**Public website:** https://u54-2330241-mvc.azurewebsites.net  
**Public API:** https://u54-2330241-api.azurewebsites.net/api/events

![Deployed website with its public URL](evidence/2026-12-08/deployed-app.png)

*Figure 1. The deployed MVC website reading events through the API. Full-size evidence images are included separately.*

<!-- pagebreak -->

## 2. Docker and local setup

Each application has its own multi-stage Dockerfile. The SDK stage restores and publishes the project. The runtime stage contains the published application and the ASP.NET runtime, without the SDK. Both containers run as the image's non-root application user and listen on port 8080 [1].

`compose.yaml` starts SQL Server 2022, the API, and MVC. A SQL health check runs before the applications start, so container startup order also accounts for database readiness [2]. The API and Identity use separate local databases. Named volumes preserve SQL data and MVC cookie-protection keys between ordinary restarts.

From the repository root, with Docker Desktop, .NET 10, and PowerShell 7 installed:

```powershell
pwsh ./scripts/Initialize-Local.ps1
docker compose up --build -d
docker compose ps
```

The initializer creates a private `.env` containing random SQL, JWT, and demo-account passwords. It preserves an existing file. MVC is available at `http://localhost:5080`; the API uses port 5081. SQL is bound to the local computer on port 14333. Both applications expose `/health`, including a database check.

The demo emails are `admin@eventticketing.test` and `member@eventticketing.test`. Their local passwords are in `.env`. `docker compose down` stops the application without removing its data. Removing volumes would erase that local data and should be deliberate.

### Matching the Azure release

The same tagged API and MVC images were run locally with Compose, using local connection settings. All 41 deployment checks passed. This verifies the released binaries as well as the new migration against SQL Server.

```powershell
$env:IMAGE_PREFIX = 'u542330241acr.azurecr.io/eventticketing'
$env:IMAGE_TAG = 'noah-20261208-fec2a8c'
docker compose up -d --no-build
pwsh ./scripts/Test-Deployment.ps1
Remove-Item Env:IMAGE_PREFIX,Env:IMAGE_TAG
```

An authorized registry login is needed on a computer that has not already pulled these images. `docs/deployment.md` provides the full setup and troubleshooting steps. Neither the local environment file nor generated credentials belong in the submitted source files.

<!-- pagebreak -->

## 3. Azure deployment and configuration

`infra/main.bicep` describes the Azure resources. `scripts/Deploy-Azure.ps1` builds and pushes both images, validates the template, applies it, configures the SQL firewall, restarts the applications, and checks their health. A new tag should be used after application changes.

```powershell
az login
az account set --subscription <subscription-id>
pwsh ./scripts/Deploy-Azure.ps1 -ImageTag <new-release-tag>
```

The defaults use Canada Central for data and West US for hosting. Existing vault secrets are reused on redeployment. The temporary deployment parameter file is removed when the script finishes. Actual names, regions, URLs, and the tag are recorded in `deployment-result.json` without passwords.

App Service uses port 8080 and HTTPS-only public access. Its health check points to `/health`. MVC uses the real API URL rather than the fake client. Forwarded HTTPS headers and a persistent cookie-key directory are configured for hosting behind App Service's proxy [3].

Each application has a managed identity with `AcrPull` on the registry and `Key Vault Secrets User` on the vault. This lets App Service retrieve images and resolve secret references without storing registry credentials in the project [3], [4]. SQL connections, the JWT signing key, and demo passwords are kept in Key Vault. Registry admin login is disabled.

The SQL firewall permits the App Services' reported outbound addresses and the deployment client's current address. It does not enable the broad exception for every Azure service. The lab currently uses a shared SQL administrator connection for both contexts; separate restricted database accounts would be a sensible follow-up.

The release adds `20261209022704_ReservationStatus` alongside the existing Identity and Events migrations. It adds a status column with `Pending` as the default for existing reservations. The seed initializer adds missing samples to an existing database. The pre-deployment check recorded 11 events and one reservation; those existing records were preserved. The sample set now contains 21 named events and eight illustrative reservations, alongside the existing verification records and two demo logins.

![Running Linux container in Azure App Service](evidence/2026-12-08/app-service.png)

*Figure 2. MVC App Service showing the running release image, B1 plan, and healthy runtime.*

<!-- pagebreak -->

## 4. Monitoring and troubleshooting

Both applications send telemetry to the shared Application Insights resource through `Azure.Monitor.OpenTelemetry.AspNetCore` 1.6.0. Telemetry is enabled when the host supplies its connection string. The cloud role names distinguish MVC from the API [5].

Structured API logs record event creation, edits, deletion, reservation creation, approval, cancellation, rejection, and booking failures. The messages use record IDs, quantities, statuses, and error codes. Passwords, JWTs, and member emails are not included in these operation messages.

The portal query below identifies the operations produced by the cloud verification run:

```kusto
traces
| where timestamp > ago(2h)
| where message has_any ("ReservationCreated", "ReservationRejected",
    "ReservationApproved", "ReservationCancelled", "ReservationStatusChanged",
    "EventCreated", "EventUpdated", "EventDeleted")
| project timestamp, cloud_RoleName, message
| order by timestamp desc
```

![Application Insights operation logs](evidence/2026-12-08/application-insights.png)

*Figure 3. Actual API operation logs from verification of the refreshed deployment.*

A separate request query distinguishes MVC and API traffic and shows successful and failed requests. The negative checks deliberately produce 401, 403, 404, and 409 responses. A 409 from a conflicting request is expected behaviour. During this refresh, an intermediate startup logged an SQL connection reset and the first cloud check timed out on MVC health. The later full run passed 41/41. Failed-attempt evidence is kept separately.

For a startup failure, check image retrieval, Key Vault reference resolution, the configured port, and SQL firewall rules first. Container logs and `/health` help separate a hosting problem from a page error. No automated alert rules were added. Logs use a 30-day workspace retention setting and a small daily ingestion cap, so monitoring still needs to be checked during the demo.

<!-- pagebreak -->

## 5. Verification results

Both xUnit projects pass: 51 API/service tests and six frontend tests. API/service tests use SQLite, with a fixed clock for the rule tests. The deployment helper separately verifies the real MVC/API/SQL Server path.

| Verification | Result on 8 December 2026 |
|---|---|
| API/service and frontend xUnit tests, Release | 57 passed, 0 failed, 0 skipped |
| Local release images with SQL Server | 41 of 41 deployment checks passed |
| Azure MVC, API, and Azure SQL | 41 of 41 deployment checks passed |
| Azure database | All three migrations and retained existing data verified |
| Application Insights | Both roles and API operation logs observed |

The deployment helper signs in through the real MVC Identity pages and uses their antiforgery tokens and cookies. It checks that MVC operations reach the real API, that admin create/edit changes persist, and that a member cannot use an admin route. Direct API calls also check anonymous 401 and member 403 responses.

Two users request the last ticket simultaneously; exactly one must win. The helper then checks status transitions, owner-only cancellation, restored inventory, and the 24-hour notice rule. It also verifies filters, calendar views, and deletion safeguards.

Run the existing tests with:

```powershell
dotnet test EventTicketing.sln -c Release
```

Run the cloud verification with an authorized Azure CLI session:

```powershell
pwsh ./scripts/Test-Deployment.ps1 `
  -WebUrl https://u54-2330241-mvc.azurewebsites.net `
  -ApiUrl https://u54-2330241-api.azurewebsites.net `
  -VaultName u54-2330241-kv `
  -ResultsFile artifacts/smoke/azure.json
```

The helper reads credentials privately from Key Vault and clears its temporary environment values. Each successful run removes its three unique test events and their inactive reservation history. It also checks that pre-existing events remain. Current output and JSON results are under `docs/evidence/2026-12-08`; future runs go under ignored `artifacts`.

These results verify the team's current implementation. They do not resolve the remaining rubric differences around Identity database access, availability filtering, conflict interpretation, and the public event calendar.

![Saved deployment and xUnit output displayed in the browser](evidence/2026-12-08/test-results.png)

*Figure 4. Screenshot of the saved command output. The text and JSON source files accompany it; this is not a screenshot of a live terminal.*

<!-- pagebreak -->

## 6. Contribution and team handoff

My assigned work covers Docker, Compose, Azure deployment, Key Vault integration, monitoring, deployment checks, and operations documentation. The frontend, API business rules, migrations, and xUnit tests came from the team. For this refresh, I deployed the merged application changes and expanded verification to cover the new features.

The refresh branch is `noah/azure-refresh-20261208`. My earlier DevOps PR #2 and Aarush's feature PR #3 are merged into `main`. The commits use my configured Git author name, Noah Bouffard. GitHub confirms that main is unprotected; Noah has push access but no administration rights. The owner must configure protection, and the team still needs to meet the meaningful-history requirement.

### Remaining work for the team

Most previously missing application features are now present. Remaining rubric questions include MVC's Identity DbContext, start-date filtering versus availability-date filtering, attendee conflict rules versus resource conflicts, and the public event calendar versus a protected administrator booking calendar. Sample reservation member IDs are illustrative rather than extra Identity login accounts. `docs/team-handoff.md` records these differences.

After any further changes, rebuild with a new tag, redeploy, rerun checks, and refresh evidence. Historical development sample credentials remain in earlier commits; current settings use generated secrets. Shared history was preserved. This release reuses the existing vault credentials instead of silently changing the demo passwords.

### Final report coordination

The final submission is one team PDF, named `420U54L-FinalProject-TeamX.pdf`. Replace the team identifier if the instructor assigned a different one. The detailed template and rubric require 10-15 body pages, with IEEE references and the required architecture, ERD, API examples, testing, deployment, and contributions sections. This shorter document supplies my part; it is not the complete team submission. The earlier specification's 5-10 page figure conflicts with that later guidance, so the team should follow the detailed template and rubric.

The team should combine these sections with the frontend/backend write-up, confirm everyone's contributions, and use the full-size screenshots and test output in the final PDF. Evidence includes the deployed app, App Service, real Insights logs, and saved test output displayed in a browser. Run the tests live again during the final rehearsal.

### AI disclosure

ChatGPT (Codex) assisted with implementing Docker and Azure files, monitoring and deployment integration, verification scripts, troubleshooting, and preparing this documentation. The team must review the work and be able to explain it during the defense.

### References

[1] Docker, "Multi-stage builds." https://docs.docker.com/build/building/multi-stage/ (accessed Dec. 7, 2026).

[2] Docker, "Control startup and shutdown order in Compose." https://docs.docker.com/compose/how-tos/startup-order/ (accessed Dec. 7, 2026).

[3] Microsoft, "Configure a custom container for Azure App Service." https://learn.microsoft.com/en-us/azure/app-service/configure-custom-container (accessed Dec. 7, 2026).

[4] Microsoft, "Use Key Vault references as app settings in Azure App Service." https://learn.microsoft.com/en-us/azure/app-service/app-service-key-vault-references (accessed Dec. 7, 2026).

[5] Microsoft, "Azure.Monitor.OpenTelemetry.AspNetCore 1.6.0," NuGet. https://www.nuget.org/packages/Azure.Monitor.OpenTelemetry.AspNetCore/1.6.0 (accessed Dec. 7, 2026).
