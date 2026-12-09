# Team handoff after the December 8 update

Noah's scope is deployment, monitoring, verification, and documentation. Aarush's merged changes in `fec2a8c` add the application features below. Deployment checks exercise those features through the real MVC/API/SQL path; they do not replace the team's review of the final specification.

| Requirement | Current implementation | Follow-up |
|---|---|---|
| FR-1 browse/details | MVC list/details use the API | Recheck after each release |
| FR-2 search/filter | Title/venue search, category, and inclusive start-date range | Confirm that event-start-date filtering meets the requested availability-date interpretation |
| FR-3 booking | Reserve 1-4 tickets for a scheduled event | Confirm the event-ticketing interpretation of booking date/time |
| FR-4 conflicts | Pending/Approved member overlaps blocked; ticket capacity claimed atomically | Confirm how the resource-overlap requirement applies to multiple attendees at one event |
| FR-5 cancellation | Owner-only; default minimum notice 24 hours; restores tickets once | Included in service/API and deployment checks |
| FR-6 own bookings/status | Pending, Approved, Rejected, Cancelled shown | Verify the final demo flow |
| FR-7 admin CRUD | Create/edit/delete; active reservations prevent deletion | Deletion removes inactive reservation history as implemented by the team |
| FR-8 approve/reject | Admin-only transitions from Pending | Approval keeps tickets held; rejection restores them |
| FR-9 calendar | Public event calendar with month/week views | This is an event calendar, not a protected administrator calendar of all bookings; resolve the rubric difference |
| FR-10 validation | MVC/API validation and clear errors | Review any further new forms |
| FR-11 authorization | Roles and owner checks on restricted operations | Positive/negative API tests and deployment checks included |
| FR-12 seeds | 21 repeatable sample events, 8 sample reservations across statuses, 2 configured demo logins | Sample reservation member IDs are illustrative; they are not extra Identity login accounts |
| TR-2 API-only path | Catalog and reservations use the API; MVC still has Identity DbContext | Strict no-DbContext-in-MVC rubric gap remains |
| TR-6 tests | 51 API/service tests and 6 frontend tests pass | Service-rule tests use SQLite with a fixed clock; review the instructor's unit-test expectation |
| TR-7/8/10 operations | Tagged MVC/API images, Azure SQL, Key Vault, Insights, expanded live checks | Current results and screenshots are under `evidence/2026-12-08/` |
| TR-9 Git | PR #2 and PR #3 are merged; GitHub confirms main is unprotected and Noah has push access without administration rights | Owner must protect main; the base main branch has 14 commits, so the meaningful-history requirement still needs attention |

## Report coordination

The previous deployment was `noah-20261207-1`. The refreshed application release is `noah-20261208-fec2a8c`, using the existing resource group and website URL. The status migration extends the current database; it does not require deleting it. Existing credentials are reused.

Combine `noah-devops-report.md` with the frontend/backend sections for the final team report. The PDF beside it is Noah's contribution, not the full team submission. The detailed report template/rubric asks for 10-15 body pages, required diagrams and API examples, IEEE references, contributions, and accurate AI disclosure. The team project still requires its demo/defense; the separate security assignment's changes do not remove that requirement.

Use the current evidence folder for release claims. The December 7 images/results remain historical evidence and should not be captioned as the refreshed interface. Run the tests live during the final rehearsal and review `noah-demo-notes.md`.
