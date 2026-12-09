# Noah's DevOps demo notes

Use these as talking points and practise the commands before the presentation. The complete team demo still needs the frontend and backend flows.

1. Open https://u54-2330241-mvc.azurewebsites.net and show that the public website is live.
2. In Azure, open `rg-u54-2330241`. Point out the two App Services, SQL database, registry, Key Vault, and Insights resource.
3. Open MVC App Service. Show the running container tag `noah-20261208-fec2a8c` and healthy runtime. Explain that both apps share a B1 Linux plan in West US because Canada Central had no B1 quota.
4. Open the Dockerfiles and Compose file. Explain the build/runtime stages, port 8080, SQL readiness check, and persistent volumes.
5. Show Key Vault **secret names and references only**. Do not reveal values. Explain that app identities retrieve images and resolve secret settings.
6. Run `dotnet test EventTicketing.sln -c Release`. The suites now contain 51 API/service tests and six frontend tests. Then show or run the deployment check against Azure for real SQL Server, concurrency, filters/calendar, and the complete booking lifecycle. The helper removes only its own three verification events afterwards.
7. In Application Insights, run the operation query from `docs/deployment.md`. Show a successful reservation and a rejection. Switch to requests to show both cloud role names and HTTP outcomes.
8. Hand off to the next team member. Be clear about the remaining application requirements in `docs/team-handoff.md`.

## Questions to prepare for

**Why Docker?** Each app is packaged with its runtime. The same tagged release images can run locally and in Azure; configuration changes by environment.

**Why two App Services?** MVC handles the website, while the API exposes event and reservation operations. They can be deployed separately, even though they currently share a hosting plan.

**How does MVC authenticate to the API?** Identity first signs the user into MVC with a cookie. MVC creates a short-lived JWT containing the user ID and roles. Its HTTP handler attaches that token to API requests. The API validates the signature, issuer, audience, and expiry, then checks authorization.

**What happens if SQL is unavailable?** The database health check fails and operations cannot complete normally. Check the connection reference, firewall, migration/container logs, and database availability. Transient retry settings do not fix a permanently incorrect connection.

**Does this meet the API-only database rule?** Catalog and reservations go through the API. MVC still has its Identity DbContext, so the strict rubric requirement remains a team issue.

**Can we remove Azure resources now?** Keep them available for the demo and grading. Afterwards, arrange removal of this project's dedicated resource group. Stopping a web app does not remove the plan's charges.

**Where are the demo passwords?** In Key Vault, accessible through `scripts/Read-DemoCredentials.ps1` for an authorized Azure account. Do not paste them into Git, the report, or screenshots.
