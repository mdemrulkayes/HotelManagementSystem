# Progress

Updated: 2026-12-23. Kept by the lead. Read this first when resuming; then check `git status`, build and test.

**Now: paused by the user on 2026-12-23** (usage limit). No agents are running. Branch `feature/hotel-modernization`, pushed to GitHub at the user's request; no pull request yet. Tasks 2.0 to 2.6 are committed. Next is task 2.7.

**To resume:** check `git status`, build the solution, run the unit tests, then follow "Next" below.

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
| 2.7 Tests, security review, hands-on test | Last | |

## Open findings

1. Medium, slice 3: saving a room, its photo rows and new photos are separate commits, so a failure halfway loses photo rows or blocks a retry. Task 3.2 must save them in one transaction.
2. Slice 3: photos of an upgraded installation do not show until the catalogue migration, because the old database stores full addresses. Stated in the README.
3. (Done) `scripts/Test-EndToEnd.ps1` exists; it still has to run against the stack (2.7).
4. Task 2.7: `SetupTests.M6_04` (integration) must expect the dropped `PasswordHash` and `RefreshToken` columns and one `identity` row in `UpgradeRuns`.
5. (Done) The unused `ApplicationUser.RefreshToken` property is deleted.
6. The `hms` database needs `start.ps1 -BackupConfirmed` again once slice 2 is deployed to it.
7. (Done) Guest checkout calls `POST api/roomorder/{id}/verify`; still to be tried in a browser (2.7).
8. (Done) The old account DTOs are deleted.
9. Task 2.7: `FreshApiTests`, `ApiFactory`, `UpgradedApiTests` and the browser journeys still use password sign-in and the removed endpoints.
10. (Done, engineer) Literal `</br />`, damaged stored session, checkout after sign-out in another tab; recheck by hand in 2.7.
11. Low, slice 3: no length limit on room names.
12. (Done) Every admin page is protected on the first request; `AccessTests` covers all routable pages. In 2.7, also check on port 5103 that guest `/profile` redirects to sign-in without a 10-second wait.

## Next

1. Task 2.7: update integration and browser tests (findings 4 and 9), security review, back up the `hms` database, `start.ps1 -BackupConfirmed`, `scripts/Test-EndToEnd.ps1`, one focused hands-on test, real Google sign-in by the user.
2. Slices 3 to 6 as in `architecture.md` section 12.
3. Delivery: full build and tests, each acceptance criterion as met, not met or not verified, then offer a pull request.

Open questions to the user:

- Move multiple hotels, reviews and the redesign to a second release, or keep the full scope? Full scope until answered.
- May the leftover folder `D:\data` (one-line test report from a setup run) be deleted?

## User decisions

- Gate 1 (requirements) and Gate 2 (design) approved.
- Vertical slices in `Business` with a shared core for slices 2 to 6, with ArchUnitNET in tests: approved.
- Google sign-in brokered through Keycloak is required (AC-ID-10).
- Local commits on the feature branch are allowed, one per verified task. The user asked for the push of 2026-12-23; ask before another push or a pull request.
- Always Docker and the shared services of `D:\GitHubRepos\Infrastructure`. Its changes for Keycloak and Mailpit are uncommitted.
- Keep the user's own changes: `.sln` deleted, `.slnx` added, Stripe key blanked in `HotelManagementSystem.Api/appsettings.json`.

## Needed from the user

- Mailjet keys, later. Mailpit is used until then.
- One real Google sign-in by hand at the end of slice 2.
- Old Stripe test key and hosted SQL Server password are in public git history: revoke or change them.
- Stripe sandbox and Google keys are in `.env`, which is git-ignored. Never print or overwrite it.

## Build, test, run

- `dotnet build HotelManagementSystem.slnx`
- `dotnet test --solution HotelManagementSystem.slnx` (needs Docker; browser tests skip unless `HMS_E2E=true` and the app runs)
- `./start.ps1`
