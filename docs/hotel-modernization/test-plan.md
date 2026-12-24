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

## Slice 2 (Identity): hands-on pass, 2026-12-24

Running stack (guest 5103, admin 5102, API 5101, Keycloak 8180, Mailpit 8025), Chromium driven by script, desktop and 360 px. Test users `qa-guest-1` to `qa-guest-4` (@example.test) were created in Keycloak and deleted afterwards. Stripe in test mode only.

| Case | Criteria | Result |
|---|---|---|
| S2-01 Register: empty, bad email, 300-char name, valid; mail in Mailpit; verify link; weak and mismatched passwords (7 chars, no upper, no lower, no digit, no symbol); policy accepted at 8 chars | ID-01, ID-09 | Pass. Registration asks for no password; it is set after the mail link |
| S2-02 Return URL after sign-in, after password reset, after registration | ID-01 | Sign-in and reset return to the page left. Registration ends on `/` (BUG-S2-3) |
| S2-03 Password reset: mail, new password, link reused | ID-09 | Pass (reused link: "Action expired") |
| S2-04 Wrong password, unknown user, 5 failures lock the account | ID-09 | Pass; message is the same generic one when locked |
| S2-05 Google button leads to accounts.google.com, no redirect error | ID-10 | Pass (not signed in at Google) |
| S2-06 Paid checkout: Stripe page shows "Sandbox", `cs_test_` session, card 4242, USD; return page "Your room is booked, Booking 13" | M3, ID | Pass. Cancel via the back arrow: "Payment not completed" page |
| S2-07 Success page reloaded, forged `session_id`, no id | ID-03 | Fail for reload (BUG-S2-2); forged and missing id show "Booking not found" (pass) |
| S2-08 Profile: name and email read-only, phone invalid/valid/empty/80 digits/HTML, reload keeps it, double click, Keycloak account link | S3-01 | Pass |
| S2-09 Signed in past 5 minutes: 9 minutes, page loads every minute, no prompt | S3-03 | Pass |
| S2-10 Sign out in tab A, act in tab B; Back; reload | S3-04, M5-06 | Pass: "Your session ended. Sign in again." and sign-in page; Back stays signed out |
| S2-11 Swagger: Authorize opens Keycloak popup, sign in, `GET /api/me` answers 200 with roles | M5-16 | Pass (dialog lists 140 scope boxes, BUG-S2-4) |
| S2-12 Admin pages anonymous redirect; `qa-guest-4` gets "Access denied" with Go home and Sign out; sign out works | ID-04 | Pass (Go home is circular, BUG-S2-5) |
| S2-13 360 px: guest home, room, profile, Keycloak login, account console; keyboard order and focus ring | NFR | Pass; Keycloak "Forgot Password?" and "Register" links are small targets (low) |
| S2-14 Second admin sign-in; another person signs in over a live session | S3-03 | Pass, by the lead: unit tests with the real cookie handler, and a browser test that failed before the fix. Room create, edit and delete by hand: not run, the screens are replaced in slice 3 |
| S2-15 demo-user and demo-admin sign-in; checkout as demo-user | ID | Pass, by the lead: 18 of 18 browser tests with the `.env` passwords |
| S2-16 Checkout after sign-out in another tab | ID | Not run: the room is now booked for good (BUG-S2-6) |
| S2-17 Keycloak down message | ID-08 | Not run (containers not to be touched) |

Bugs
- BUG-S2-1: withdrawn. The `.env` passwords work; the test script had read them wrongly.
- BUG-S2-2, low (guest developer): reloading `/success-payment?session_id=...` after a paid booking shows "Booking not found. There's no booking waiting to be confirmed on this device", although the booking exists. Expected: show the confirmation again.
- BUG-S2-3, low (identity): registration through the mailed link lands on `/`, not on the page the person left (ID-01).
- BUG-S2-4, low (API): Swagger authorization dialog lists every realm scope (140 boxes, incl. `service_account`, `kc-admin-api`).
- BUG-S2-5, low (admin developer): for a signed-in non-admin, "Go home" opens `/`, which shows the same access-denied text.
- BUG-S2-6, expected until slice 4 (baseline `IsBooked`): after one payment the room "Garden Double" is booked for all dates and the button is disabled. "Garden Double" cannot be paid again until its flag is cleared.
- Observation: Google's consent screen is named "Quizzer"; Stripe's checkout asks for the email again (not prefilled).
