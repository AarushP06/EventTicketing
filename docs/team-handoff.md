# Team handoff against the final specification

Noah's agreed scope is DevOps and documentation. This branch does not implement Aarush's or Ryan's missing application features. The proposal's narrower scope does not override the final specification.

| Requirement | Current state | Team follow-up |
|---|---|---|
| FR-1 browse/details | Implemented | Recheck deployed pages after merging |
| FR-2 search/filter | Category only | Add name and availability-date filtering |
| FR-3 booking | Scheduled-event reservations and quantity | Confirm event-ticketing interpretation |
| FR-4 conflicts | Member overlap and overselling protected | Confirm interpretation of resource/approved-booking conflicts |
| FR-5 cancellation | Missing | Add owner-only cancellation and its notice rule |
| FR-6 own bookings/status | List exists; status absent | Add status and display it |
| FR-7 admin CRUD | Create/edit/list exist | Add protected deletion and handling of reserved events |
| FR-8 approve/reject | Missing | Add pending/approved/rejected lifecycle |
| FR-9 calendar | Missing | Add a protected week/month calendar |
| FR-10 validation | Existing forms/API validate | Extend checks to new features |
| FR-11 authorization | Existing routes tested | Protect and test every new route |
| FR-12 seeds | Nine events and two configured users | Supply at least 20 repeatable event resources |
| TR-2 / API-only data path | MVC directly uses Identity DbContext | Resolve the strict no-DbContext-in-MVC rubric requirement |
| TR-6 rule tests | 34 API integration tests, no cancellation tests | Add focused conflict/cancellation unit tests and new lifecycle cases |
| TR-7/8/10 DevOps | Both apps deployed; 16/16 cloud checks and 16/16 matching-image local checks passed; real Insights logs observed | Redeploy and retest after application merges |
| TR-9 Git | Noah's DevOps commits are pushed; GitHub confirmed `main` is unprotected on Dec. 7; Noah has push access but no repository administration access | Repository owner must enable main protection; team must meet the meaningful-history requirement |

No fake commits, test results, screenshots, or implemented-feature claims are used to fill these gaps.

## Report coordination

Submit one team PDF named `420U54L-FinalProject-TeamX.pdf`, with 10–15 body pages excluding cover, references, and appendix. Follow the supplied template and IEEE reference style. Noah documents the existing code and deployment; teammates should verify their contributions and refresh the report after implementing missing features.

Required screenshots show the deployed app, Azure App Service, Application Insights activity, and test output. The security investigation report is separate. The final project still requires the team demo and defense.

Noah's editable contribution is in `noah-devops-report.md`, with a PDF beside it. It supplies deployment, operations, verification, and disclosure material for the shared report, rather than claiming to be the final team submission. `noah-demo-notes.md` supports the presentation. Full-size screenshots and saved results are in `evidence/`.

Draft review: https://github.com/AarushP06/EventTicketing/pull/2. The work is on the feature branch and has not been merged into `main`. The repository owner needs to configure protection because Noah's account does not have that permission. No Git history was rewritten.
