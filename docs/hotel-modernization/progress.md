# Progress

Updated: 2026-12-24. Kept by the lead. Read this first when resuming; then check `git status`, build and test.

**Now: slice 2 is done except the real Google sign-in by the user. Slice 3 is being built.** Work moved to another computer on 2026-12-24: Infrastructure is at `C:\Users\cefalo\source\repos\Infrastructure` there, and the database and realm are a fresh installation. The user filled its `.env`, including Stripe test and Google keys.

## Slice 1 tasks

| Task | State | Verified by |
|---|---|---|
| 1.1 .NET 11, hosting, email, errors | Done | Lead: build and unit tests |
| 1.2 Database setup and upgrade | Done | Engineer on SQL Server 2025; integration tests |
| 1.3 Contracts, removal of AutoMapper and Mailjet | Done | Lead: build, tests, package audit |
| 1.4 Guest site and shared components | Done | Lead: build, tests, screenshots |
| 1.5 Admin site | Done | Lead: build with 0 warnings, tests, screenshot |
| 1.6 Docker, start script, CI | Done locally | Engineer; GitHub Actions itself has never run |
| 1.7 Automated tests | Done; the 2 bugs they found are fixed | Lead: 192 passed, 0 failed, 14 skipped of 206 |
| Security and code review | Done, 8 findings, 6 fixed | Lead: tests; nginx log checked in a container |
| Hands-on test, `test-plan.md`, first Stripe sandbox checkout | Done: no critical or high bugs, 1 medium (fixed), 4 low; Stripe paid and cancelled checkouts passed | Tester, on the running stack |

## Slice 2 tasks

| Task | State | Files being edited |
|---|---|---|
| 2.0 ArchUnitNET and architecture test; 2.1 account contracts and logic | Done. Lead: code read, 263 of 263 unit tests with SQL Server | |
| 2.2 Identity schema and upgrade step | Done. Lead: 153 of 153 unit tests on this task alone, incl. SQL Server; the integration test `SetupTests.M6_04` must be updated (2.7) | |
| 2.3 Token checks, admin and guest sign-in | Done. Lead: same test run. Engineer: live sign-in, sign-out and renewal on both sites with a throwaway Keycloak | |
| 2.4 Guest pages | Done. Lead: 294 of 294 unit tests with SQL Server, build with 0 warnings. Not yet tried with a real Keycloak sign-in in the browser | |
| 2.5 Admin pages | Done. Lead: 294 of 294 unit tests with SQL Server, build with 0 warnings. Not yet tried with a real Keycloak sign-in in the browser | |
| 2.6 Realm, Google, provider guide | Done. Lead: diff read, Google button live, compose valid, no leaks in tracked files. Engineer: realm script run twice, tokens and brokered sign-in checked. Open: `start.ps1` end to end, browser tests, real Google sign-in | |
| 2.7 Tests, security review, hands-on test | Done. Lead: 300 unit, 154 integration, 18 of 18 browser tests; a paid and a cancelled Stripe test checkout by hand. Review: 3 medium, 3 low, all fixed. Open: real Google sign-in by the user | |

## Slice 3 tasks

| Task | State | Files being edited |
|---|---|---|
| 3.1 Catalogue schema, upgrade step, demo data | Done. Lead: migration read, 311 of 311 unit tests with SQL Server, 154 integration tests incl. the upgrade test | |
| 3.2 Services and use cases, with 3.3 image files | Done. Lead: code read, 500 of 500 unit tests with SQL Server, 154 of 154 integration tests. Room photos are capped at 20 per room (engineer's assumption) | |
| 3.4 Guest search, filters, room page | Done. Lead: code read, tests, screenshots at 1280 and 360 px | |
| 3.5 Admin rooms, hotels, types and amenities; 3.6 settings | Done. Lead: build 0 warnings; 538 unit, 154 integration, 18 browser tests; `start.ps1` with a new database shows the demo hotels. Admin pages not yet used by hand | |
| 3.7 Tests of slice 3 | Merged. Lead: 291 of 291 integration and 79 of 79 browser tests after the fixes | |

## Slice 4 tasks

| Task | State | Files being edited |
|---|---|---|
| 4.1 Bookings schema and upgrade step | Done. Lead: migration and step read, 547 of 547 unit tests with SQL Server, 6 of 6 upgrade tests. Integration tests that query `RoomOrderDetails` in SQL (`UpgradedApiTests`, `PermissionMatrixTests`) fail until 4.6 | |
| 4.2 Contracts, `BookingRules`, `IPaymentGateway`, search dates, quote, checkout, booking | Done. Lead: checkout, lock and price code read; 673 of 673 unit tests with SQL Server | |
| 4.3 Stripe gateway, payment use cases, webhook, hold worker; 4.4 guest pages | After 4.2, in parallel | |
| 4.6 tests, security review, hands-on test | Waiting | |

Slice 4 also deletes the old room code that only the old checkout still uses: `api/hotelrooms`, `Business/Core`, `Business/Persistence`, `RoomMapping`, `HotelRoomDTO` and its image and request types.

The running stack is slice 3.

## Interrupted on 2026-12-24 (usage limit)

All agents were stopped; "Running" below means interrupted. The unfinished files are committed as "WIP: interrupted work, not verified" on the local branches `wip/guest` (5.4), `wip/mail` (emails), `wip/rev` (reviews), `wip/pay` (refunds) and `wip/clean` (old code removal, integration tests). To resume: read each branch's last commit, finish the task, verify, then merge. `wip/life` (4.2, 5.2, 5.5, tables) passed 789 of 790 unit tests; the one failure, a menu expectation, is fixed in `wip/clean`. Worktrees are in the session scratchpad; if it is gone, run `git worktree prune` and create them again from the branches. `scratchpad/heavy.ps1` only runs one full test suite at a time (named mutex); write it again if needed.

## Slices 5 and 6, started early

User decision (2026-12-24): develop slices 4 to 6 in parallel with more agents, then test (see Next). At most 6 agents at once and one full test run at a time, because memory runs out. Every agent works in its own worktree `wt-<name>` in the session scratchpad, on branch `wip/<name>`; the lead merges them one at a time after a build and tests.

| Task | State | Files being edited |
|---|---|---|
| 5.1 `Emails` and 6.1 `Reviews` schema | Coded, committed on `wip/db`, migrations read by the lead; merged in `wt-merge`, tests running | |
| Dashboard part of 6.2 and page A1 of 6.4 | Merged. Lead: service read, 592 of 592 unit tests with SQL Server on the merged code. To do with 5.3: count failed emails (now always 0), check the link to the bookings page | |
| 4.5 and 5.6 settings, 6.6 README | Merged. Lead: diff read, compose and script syntax valid. Not run yet: Stripe CLI, `start.ps1` with the new options, README backup and restore commands; check them in the slice 4 hands-on test | |
| 4.3 Stripe gateway, payment use cases, webhook, hold worker | Coded, committed on `wip/pay` (rebased on `wip/life`). Lead: confirmation, release and gateway code read; session parameters accepted by real Stripe test mode | |
| 5.2 and 5.5 cancellation, my bookings, admin bookings | Coded, committed on `wip/life`, services read by the lead. Merge after 4.2. To check then: 3 unit tests that failed only because of the 4.2 snapshot. Still open: emails in `CancelBooking.WriteCancellationEmail`, email state and filter in A6, styles for `.review-row` and `.hint` | |
| 4.4 guest booking pages | Coded, committed on `wip/guest`, booking page read by the lead. Merge after 4.2 and 5.2. Browser tests that use the old checkout (`GuestJourneys.M2_03`) must be rewritten | |
| Remove the old checkout and room code, update integration and browser tests | Running (`backend-engineer-api`, `wt-clean`, from `wip/pay` + guest pages) | old code, `IntegrationTests/**`, `EndToEndTests/**` |
| How to merge | `wip/life` holds 4.2 + 5.2 + 5.5 + the tables. `wip/pay`, `wip/mail` and `wip/rev` start from it. `wip/guest` still starts from `wip/snap42`: `git rebase --onto <target> wip/snap42 wip/guest`. Never merge `wip/snap42`. Target for all: `wip/clean`. At the end add the email call in `ProcessSession.QueueConfirmationEmail` | |
| 5.3 emails: outbox, sender, worker, email state in A6 and dashboard | Running (`wt-mail`, from `wip/life`) | `Business/Emails`, `Api/Infrastructure/{Email,Workers}`, small parts of A6 and dashboard |
| 5.3 refunds: `ProcessRefund`, worker, refund notices | Running (same engineer, `wt-pay`) | `Business/Payments`, `Api/Infrastructure/Payments`, `Api/Workers` |
| 6.2 and 6.4 reviews: services, API, admin page A7 | Running (`wt-rev`, from `wip/life`) | `Business/Reviews`, `Common/Contracts/Reviews`, admin `Pages/Reviews` |
| 6.3 reviews in the guest site | After 5.4 and the reviews API, same engineer (`wt-guest`) | |
| 5.4 My bookings page | Running (same engineer, `wt-guest`) | `BlazorWasm/**`, `UnitTests/Guest` |

## Open findings

1. (Done, 3.2) Saving a room, its photo rows and new photos are separate commits, so a failure halfway loses photo rows or blocks a retry. Task 3.2 must save them in one transaction.
2. (Done, 3.1) Photos of an upgraded installation do not show until the catalogue migration, because the old database stores full addresses. Stated in the README.
3. (Done) `scripts/Test-EndToEnd.ps1` runs against the stack.
4. (Done) `SetupTests.M6_04` (integration) must expect the dropped `PasswordHash` and `RefreshToken` columns and one `identity` row in `UpgradeRuns`.
5. (Done) The unused `ApplicationUser.RefreshToken` property is deleted.
6. On the first computer only: the `hms` database needs `start.ps1 -BackupConfirmed` again once slice 2 is deployed to it.
7. (Done) Guest checkout calls `POST api/roomorder/{id}/verify`; still to be tried in a browser (2.7).
8. (Done) The old account DTOs are deleted.
9. (Done) `FreshApiTests`, `ApiFactory`, `UpgradedApiTests` and the browser journeys still use password sign-in and the removed endpoints.
10. (Done, engineer) Literal `</br />`, damaged stored session, checkout after sign-out in another tab; recheck by hand in 2.7.
11. (Done, 3.2) No length limit on room names.
12. (Done) Every admin page is protected on the first request; `AccessTests` covers all routable pages. In 2.7, also check on port 5103 that guest `/profile` redirects to sign-in without a 10-second wait.
13. (Checked) An attacker who registers a victim's address first keeps no access after the victim signs in through Google: Keycloak demands proof by mail and a new password (`KeycloakTests`).
14. Low, slices 3 and 4: `GET api/hotelrooms/{id}` not found still answers in the old shape; `RoomOrderDTO` requires a name and email the server ignores. Both are replaced there.
15. A changed `HMS_DEMO_*_PASSWORD` does not reach an existing realm: the script never changes passwords. Set it in the Keycloak console.
16. (Done) A sign-in over another person's live admin session kept the session key. Fixed; the browser test replays the old key and failed before the fix.
17. (Done) The dev database was recreated for slice 3. Backup of the slice 2 test data: `hms-dev-slice2-20261224.bak` in the SQL Server data folder; it can be deleted.
18. Low, from the hands-on test: reloading the success page says "Booking not found" (slice 4 replaces the page); after registration through the mailed link the person lands on the home page; the Swagger sign-in dialog lists every realm scope (fix with 3.7); "Go home" is circular for a signed-in non-admin on the admin site (task 3.5).
19. Medium, **blocks deploying slice 4**: since task 4.1 the old checkout (`CreateOrder`, `VerifyOrderPayment`) confirms without the room lock, an overlap test or a check that the booking is still Pending, and the old room page never shows a room as booked. Not fixed, because slice 4 deletes this code. Do not run `start.ps1` or push from a commit that still has `VerifyOrderPayment.cs`. Its replacement `ProcessSession` must have tests for a confirmation from every other status and for an overlap.
20. (Done with 6.1) Demo room sizes are square feet now.
21. Low, look: photo tiles in the admin room form stack Earlier, Later and Remove; at 360 px the Delete button of the rooms list wraps to its own line.

## Next

1. **Code:** finish and merge every task of slices 3 to 6, one merge at a time, each with a build and unit tests. Coding ends when all are merged, the tests pass and the stack runs.
2. **Test:** only when no engineer is running. Freeze and deploy one commit. 3 testers in parallel, with own accounts and data: (a) guest site from search to payment, cancellation and reviews; (b) admin site, roles, 360 px, keyboard, accessibility; (c) integration, races, webhook, upgrade and browser tests (4.6, 5.7, 6.7). No code changes until the report is final.
3. **Report:** `docs/hotel-modernization/bug-report.md`, all bugs with steps to reproduce, sorted by severity.
4. **Fix:** engineers start again and fix every bug in the report; the testers repeat the steps. At most 3 rounds.
5. **Security scan:** one short, read-only scan of the code by `code-security-reviewer`; critical and high findings are fixed, the rest listed. It replaces the review after each slice in `architecture.md` 12.7.
6. **Delivery:** full build and tests, each acceptance criterion as met, not met or not verified, then offer a pull request.

Open questions to the user:

- Move multiple hotels, reviews and the redesign to a second release, or keep the full scope? Full scope until answered.
- May the leftover folder `D:\data` (one-line test report from a setup run) be deleted?

## User decisions

- Gate 1 (requirements) and Gate 2 (design) approved.
- Vertical slices in `Business` with a shared core for slices 2 to 6, with ArchUnitNET in tests: approved.
- Google sign-in brokered through Keycloak is required (AC-ID-10).
- Payments always use Stripe, in test mode locally. No fake gateway or simulated payment in the app; test doubles only inside the test projects (2026-12-24). Architecture 6.8 is updated.
- Finish all coding, then 3 testers, with no engineer running while they test; one final bug report with steps to reproduce; then the engineers fix all of it; one short security scan of the code at the very end (2026-12-24). The `/dev-team` skill says the same now.
- Local commits on the feature branch are allowed, one per verified task. The user asked for the push of 2026-12-23; ask before another push or a pull request.
- Always Docker and the shared services of `D:\GitHubRepos\Infrastructure`. Its changes for Keycloak and Mailpit are uncommitted.
- Keep the user's own changes: `.sln` deleted, `.slnx` added, Stripe key blanked in `HotelManagementSystem.Api/appsettings.json`.

## Needed from the user

- Mailjet keys, later. Mailpit is used until then.
- One real Google sign-in by hand at the end of slice 2.
- Old Stripe test key and hosted SQL Server password are in public git history: revoke or change them.
- Stripe sandbox and Google keys are in `.env` on both computers; it is git-ignored. Never print or overwrite it.

## Build, test, run

- `dotnet build HotelManagementSystem.slnx`
- `dotnet test --solution HotelManagementSystem.slnx` (needs Docker; SQL Server unit tests skip unless `HMS_TEST_SQL` holds a server connection string; browser tests skip unless `HMS_E2E=true` and the app runs)
- `./start.ps1`
