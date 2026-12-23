# Progress

Updated: 2026-12-23. Kept by the lead. Read this first when resuming; then check `git status`, build and test.

**Now:** delivery slice 2 (identity), build; slice 1 is tested by hand. Branch `feature/hotel-modernization`. Slice 1 is committed locally (`fad88fd`); nothing is pushed.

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
| 2.4 Guest pages | Running (guest engineer) | `BlazorWasm`, `Components`, `UnitTests/Guest` |
| 2.5 Admin pages | Running (admin engineer) | `BlazorServer`, `UnitTests/Admin` |
| 2.6 Realm, Google, provider guide | Done. Lead: diff read, Google button live, compose valid, no leaks in tracked files. Engineer: realm script run twice, tokens and brokered sign-in checked. Open: `start.ps1` end to end, browser tests, real Google sign-in | |
| 2.7 Tests, security review, hands-on test | Last | |

## Open findings

1. Medium, slice 3: saving a room, its photo rows and new photos are separate commits, so a failure halfway loses photo rows or blocks a retry. Task 3.2 must save them in one transaction.
2. Slice 3: photos of an upgraded installation do not show until the catalogue migration, because the old database stores full addresses. Stated in the README.
3. (Done) `scripts/Test-EndToEnd.ps1` exists; it still has to run against the stack (2.7).
4. Task 2.7: `SetupTests.M6_04` (integration) must expect the dropped `PasswordHash` and `RefreshToken` columns and one `identity` row in `UpgradeRuns`.
5. (Done) The unused `ApplicationUser.RefreshToken` property is deleted.
6. The `hms` database needs `start.ps1 -BackupConfirmed` again once slice 2 is deployed to it.
7. Task 2.4: guest checkout is broken until `HotelRoomService.cs` and `Success_payment.razor` call `POST api/roomorder/{id}/verify` instead of the two removed "mark" endpoints.
8. After 2.4 and 2.5: delete the old account DTOs (`AuthenticationDTO`, `ConfirmEmailDTO`, `ForgotPasswordDTO`, `PasswordResetDTO`, `UserDTO`, `UserRequestDTO`).
9. Task 2.7: `FreshApiTests`, `ApiFactory`, `UpgradedApiTests` and the browser journeys still use password sign-in and the removed endpoints.
10. Low, task 2.4: password messages show a literal `</br />`; a damaged stored session breaks the guest site; an open tab can still start checkout after sign-out in another tab. The first two should go away with the old account pages; check all three.
11. Low, slice 3: no length limit on room names.
12. Task 2.5: an anonymous request for admin `/hotel-rooms` got 200 with an empty page frame instead of a redirect. Sent to the admin engineer.

## Next

1. Collect the 2.4 and 2.5 reports, delete the old account DTOs, verify, commit; then 2.7.
2. Open question to the user: move multiple hotels, reviews and the redesign to a second release, or keep the full scope.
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
