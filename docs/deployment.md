# Deployment and operations

## Local setup

1. Install .NET 10, PowerShell 7, and Docker Desktop with Linux containers.
2. Clone the repository and switch to the agreed branch.
3. Run `pwsh ./scripts/Initialize-Local.ps1`; keep the generated `.env` private.
4. Run `docker compose up --build -d` from the repository root.
5. Check both `/health` endpoints and open `http://localhost:5080`.
6. Sign in using the demo emails and their generated `.env` passwords.
7. Run `dotnet test EventTicketing.sln -c Release` and `pwsh ./scripts/Test-Deployment.ps1`.

SQL data survives in `sql-data`; MVC cookie keys survive in `web-keys`. Normal `docker compose down` keeps them. For macOS/Linux without PowerShell, copy `.env.example` to `.env` and replace all four credential placeholders with strong independent values. The JWT key needs at least 32 characters. SQL Server's Linux image requires amd64 support.

## Azure setup

1. Sign in with Azure CLI and verify the subscription with `az account show`.
2. Check allowed regions and hosting quota. The script supports separate `-Location` and `-AppLocation` values.
3. Run `pwsh ./scripts/Deploy-Azure.ps1 -ImageTag <unique-tag>`.
4. The script creates the group/Basic ACR, builds and pushes both images, and validates/applies `infra/main.bicep`.
5. Bicep provisions the shared B1 plan, two App Services, Basic SQL, Key Vault, Log Analytics, and Application Insights.
6. App identities get `AcrPull` and `Key Vault Secrets User`; registry admin login stays disabled.
7. SQL, JWT, and demo secrets use secure parameters and Key Vault. The temporary parameter file is removed.
8. The script permits the apps' reported SQL outbound addresses and the current deployment client, then restarts the apps.
9. Existing migrations initialize the cloud database. Identity and domain migrations have distinct IDs; Identity still lives in MVC, as noted in the handoff.
10. API and MVC `/health` must return 200. Check the public pages and run the cloud smoke check too.

Hosting uses port 8080, HTTPS-only App Service, forwarded HTTPS headers, real API mode, and persistent MVC keys under `/home`. The two apps must share issuer/audience/signing settings. The public `deployment-result.json` records actual resource names, regions, tag, and URLs without secret values.

## Verify the cloud release

```powershell
pwsh ./scripts/Test-Deployment.ps1 -WebUrl <mvc-url> -ApiUrl <api-url> -VaultName u54-2330241-kv -ResultsFile artifacts/smoke/azure.json
```

The helper loads secrets without printing them and clears its temporary environment. It checks search/date filters, month/week calendar pages, pending status, approval, owner-only cancellation, the cancellation notice rule, rejection, access restrictions, and last-ticket concurrency against the real MVC/API/SQL deployment. It creates three unique verification events and then deletes only those events and their inactive reservation history. If a run fails, the result JSON records the verification IDs for follow-up cleanup.

To run the cloud image versions locally, set `IMAGE_PREFIX` to `u542330241acr.azurecr.io/eventticketing` and `IMAGE_TAG` to the released tag, then run `docker compose up -d --no-build`. Clear the temporary overrides afterward. This reuses the released binaries while Compose supplies local database settings.

## Application Insights

Select the shared Insights resource and use cloud role names to distinguish MVC/API. Example queries:

```kusto
requests
| where timestamp > ago(1h)
| project timestamp, cloud_RoleName, name, resultCode, success
| order by timestamp desc
```

```kusto
traces
| where timestamp > ago(1h)
| where message has_any ("ReservationCreated", "ReservationRejected", "ReservationApproved",
    "ReservationCancelled", "ReservationStatusChanged", "EventCreated", "EventUpdated", "EventDeleted")
| project timestamp, cloud_RoleName, message, customDimensions
| order by timestamp desc
```

Workspace equivalents are `AppRequests` and `AppTraces`. Allow for ingestion delay. Container logs and health checks are useful while startup or a Key Vault reference is failing. Do not expose demo passwords in evidence screenshots.

## Troubleshooting

| Symptom | Check |
|---|---|
| SQL unhealthy | Docker memory, SQL logs, and whether `.env` changed while an older volume remained |
| App exits at startup | Connection string, SQL readiness/firewall, and migration logs |
| API 401 after sign-in | Matching issuer, audience, signing key, and bearer handler |
| Admin 403 | Identity role and a fresh sign-in cookie |
| Azure 502/503 | Image-pull identity, port 8080, SQL firewall, Key Vault reference status, and container logs |
| HTTPS redirect loop | Forwarded-header setting in App Service |
| Cookies fail after restart | Persistent key directory is mounted and writable |
| Missing Insights data | Connection setting, time range, role, and ingestion delay |
| Region rejected | Allowed-location policy and hosting quota; select explicit AppLocation |

## Redeploy and handoff

Use a new image tag after code changes. Re-run tests and deployment checks, then refresh report screenshots. Existing vault secrets are reused; rotation must be deliberate and verified. Keep resources live for the presentation/grading period, then arrange removal of the dedicated group. The scripts do not modify unrelated projects.

### December 8 release

The application source for `noah-20261208-fec2a8c` is team commit `fec2a8c`. The deployment uses the existing Azure resources and credentials. The API applies `20261209022704_ReservationStatus` at startup; this adds a non-null status column with `Pending` for existing reservations. The seed initializer adds missing samples to an existing database rather than requiring a reset.

Before redeploying, inspect the migration and record existing data. After deployment, verify all three migration IDs, the larger seed set, and preservation of existing event/reservation IDs. The migration's timestamp is its source-code identifier. Use the deployment result's UTC timestamp to identify when it actually ran.

The refresh exposed a slow redeployment step: rewriting unchanged SQL firewall rules delayed app restarts. The script now compares allowed addresses and adds only missing rules, using address-based names that cannot overwrite a different legacy rule when sorting changes. The successful resumed run skipped all 25 already-allowed app addresses.

An intermediate container startup recorded a SQL login connection reset, and the first cloud verification attempt timed out on MVC health. The subsequent container reached its listening state and the full rerun passed 41/41. Failed-attempt evidence is retained separately from the successful results.

Release-specific verification and screenshots are under `docs/evidence/2026-12-08/`. The evidence directly under `docs/evidence/` describes the previous December 7 release.
