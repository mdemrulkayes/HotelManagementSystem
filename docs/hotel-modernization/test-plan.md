# Test plan: Hotel modernization

Date: 2026-12-23. Covers delivery slice 1 (platform). Later slices are added when they are delivered. Criteria are in [requirements.md](requirements.md), reference behaviour in [baseline.md](baseline.md). IDs omit `AC-`.

## Environment and data

- Local Docker stack started with `./start.ps1` on the shared SQL Server, Keycloak and Mailpit. Guest 5103, admin 5102, API 5101, mail 8025.
- Database `HotelManagementSystem`, empty at the start of the run.
- Test data: users `qaf-*@example.test`, rooms `QAF ...`, generated PNG and invalid files. Removed after the run.
- Stripe: sandbox test key from `.env`, test card 4242, invented data.
- The images under test were built before slice 2 edits started in the working tree. Source checks (build, packages, secrets) ran later, on a tree that was already changing.

## Traceability, slice 1

Manual = run by hand in this pass. Auto = candidate for `qa-automation`.

| Criterion | Cases (check) | Priority | Type | Result |
|---|---|---|---|---|
| M1-01 | TC1: clean copy of the tree, `dotnet build`; every project targets net11.0 | High | Auto (CI) | Not run to completion: solution build failed in a test project being edited for slice 2. The three app images built |
| M1-02 | TC2: package audit, no High or Critical, no preview, no AutoMapper | High | Auto (CI) | Pass |
| M1-03 | TC3: `./start.ps1`; each app healthy and serves its first page | High | Auto | Pass |
| DK-01 | TC4: start from stopped Docker engine; only `mssql`, `keycloak`, `mail` started | Medium | Manual | Partly: shared services start and apps work; stopped-engine start not run |
| DK-02 | TC5: compose declares no SQL Server or Keycloak, joins the shared network, own database | High | Manual | Pass |
| CI-01 | TC6: push or pull request to `main` builds and tests without owner credentials | High | Manual | Not run (workflow read only, nothing pushed) |
| CI-02 | TC7: build error, failing test or advisory fails the run; no secrets in logs | High | Manual | Not run on GitHub. Secret scan step fails locally on the current tree |
| M2-10 | TC8: database unavailable on guest, API, admin list, edit, create, sign-in: generic message, reference id, details in log. TC9: unknown role and unknown room give 500 without detail | High | Auto | Pass |
| M2-11 | TC10: preflight and GET from configured origin, other origins and `null` | High | Auto | Pass |
| M2-12 | TC11: gitleaks and pattern search on tracked and untracked, non-ignored files | High | Auto (CI) | Pass: no real credential (2 dummy Stripe keys in a test file) |
| M6-04 | TC12: upgrade the baseline database; section 7 rules hold | High | Auto | Not run in this pass |
| M7-01 | TC13: documented test command without Stripe or mail keys | High | Auto (CI) | Not run in this pass |

## Regression against baseline

| Case | Steps and expected result | Auto | Result |
|---|---|---|---|
| R1 guest account | Sign up (empty, invalid, weak, duplicate, double click), confirm by mailed link, sign in, return URL, sign out, forgot and reset password, reused link | Yes | Pass (BUG-2) |
| R2 admin account | Same on the admin site; guest account refused with a message | Yes | Pass |
| R3 change password | API: wrong old, weak, mismatch, success, old password refused, refresh | Yes | Pass |
| R4 rooms | List, details, empty state, dates carried over, reload, Back | Yes | Pass |
| R5 admin rooms | Create, duplicate name, invalid numbers, edit, abandon edit, delete cancel and confirm, unknown id | Yes | Pass (BUG-4) |
| R6 images | `.txt`, renamed text, empty, over 5 MB, 1.6 MB, several files | Yes | Pass |
| R7 payment | Stripe hosted checkout paid; checkout cancelled; Back from Stripe | Sandbox smoke only | Pass |
| R8 failure | API stopped and restarted; admin restarted with page open | Yes (API stopped) | Pass |
| R9 session | Altered token, unreadable stored session, sign out in a second tab | Yes | Altered token passes (BUG-3, BUG-5) |
| R10 layout | 360 px on guest and admin screens, menus, keyboard focus | Yes | Pass |

## Risks

- Slice 1 is not safe to expose; the known security defects remain until slices 2 and 4.
- Upgrade of real data (M6-04) and CI on GitHub are unproven until run.
- Stripe confirmation relies on the browser returning until slice 4.
