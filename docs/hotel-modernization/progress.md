# Progress

Updated: 2026-12-23. Kept by the lead. Read this first when resuming; then check `git status`, build and test.

**Now:** delivery slice 2 (identity), build; the hands-on test of slice 1 is still running. Branch `feature/hotel-modernization`. Slice 1 is committed locally (`fad88fd`); nothing is pushed.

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
| Hands-on test, `test-plan.md`, first Stripe sandbox checkout | Running (uses the `hms` stack, ports 5101 to 5103) | |

## Slice 2 tasks

| Task | State | Files being edited |
|---|---|---|
| 2.0 ArchUnitNET and architecture test; 2.1 account contracts and logic | Running (API engineer) | `Common`, `Business`, `Api/Controllers`, `UnitTests/{Business,Architecture}` |
| 2.2 Identity schema and upgrade step | Done. Lead: 153 of 153 unit tests on this task alone, incl. SQL Server; the integration test `SetupTests.M6_04` must be updated (2.7) | |
| 2.3 Token checks, admin and guest sign-in | Running (platform engineer) | `Program.cs` of all three apps, their auth code and settings, `Directory.Packages.props` |
| 2.4 Guest pages, 2.5 admin pages | Wait for 2.3 | |
| 2.6 Realm, Google, provider guide | Waits for the hands-on test, which uses the stack | |
| 2.7 Tests, security review, hands-on test | Last | |

## Open findings

1. Medium, slice 3: saving a room, its photo rows and new photos are separate commits, so a failure halfway loses photo rows or blocks a retry. Task 3.2 must save them in one transaction.
2. Slice 3: photos of an upgraded installation do not show until the catalogue migration, because the old database stores full addresses. Stated in the README.
3. `scripts/Test-EndToEnd.ps1` is named in architecture section 10 but does not exist.
4. Task 2.7: `SetupTests.M6_04` (integration) must expect the dropped `PasswordHash` and `RefreshToken` columns and one `identity` row in `UpgradeRuns`.
5. After 2.1: delete the unused `ApplicationUser.RefreshToken` property and its `Ignore` line.
6. The `hms` database needs `start.ps1 -BackupConfirmed` again once slice 2 is deployed to it.

## Next

1. Collect the hands-on test report, fix, rerun build and all tests, commit.
2. Slice 2 (identity): verify and commit 2.0 to 2.3, then 2.4 to 2.7.
3. Slices 3 to 6 as in `architecture.md` section 12.

## User decisions

- Gate 1 (requirements) and Gate 2 (design) approved.
- Vertical slices in `Business` with a shared core for slices 2 to 6, with ArchUnitNET in tests: approved.
- Google sign-in brokered through Keycloak is required (AC-ID-10).
- Local commits on the feature branch are allowed, one per verified task. No push or pull request without asking.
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
