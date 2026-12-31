# Business analysis: Hotel Reservation System modernization

Date: 2026-12-22. All findings below come from **reading code**. Nothing was built or run for this document.

## 1. Request and problem

**Stated by the user:** "This is a very old project with .NET 8. Now we need to modernize this and update to latest. Also understand the project and its demo project. Make sure all available features are working and add other new features from your analysis."

**Stated in README:** a demo project to create a room, book a room and configure payment.

**Stated as context by the lead:** all three apps build on net8.0; no tests or CI; target is .NET 11.

**Later decisions by the user (relayed by the lead, 2026-12-22).** They override earlier defaults; sections 4 and 5 still describe the code as it is today.
- Remove Facebook login. Sign in through OAuth 2.0 / OpenID Connect with any provider by configuration; Keycloak for now.
- The committed mail keys no longer work; keys will follow, so email is optional.
- Features previously left out of the release are now included (section 8).
- Always run apps and databases in Docker, reusing `D:\GitHubRepos\Infrastructure`.

**Problem**
- .NET 8 reached end of support on 2026-11-10, so it no longer receives security fixes ([Microsoft blog](https://devblogs.microsoft.com/dotnet/dotnet-8-9-end-of-support/)).
- The core promise, booking and paying for a room, is not reliable: availability ignores dates, and price and payment status are taken from the browser.
- Several flaws let a visitor gain admin rights or act as another user.

**Assumption:** "demo project" means this repository is itself a demo (sample or showcase), not a second codebase. See Q1.

## 2. Goals and success measures

Targets are proposed here and need confirmation.

| Goal | Measure |
|---|---|
| G1 Supported platform | All apps target the latest .NET and build with 0 errors; 0 packages with known High or Critical advisories; 0 preview, alpha or rc packages |
| G2 Existing features work | 100% of the features in section 4 that are kept (all but Facebook login; account features move to the identity provider) pass a scripted walkthrough |
| G3 Trustworthy bookings | In automated tests: 0 overlapping confirmed bookings for a room, including simultaneous attempts; 100% of tampered price, payment or role requests rejected |
| G4 No exposed secrets or privilege escalation | 0 credentials in the working tree; no anonymous path to the Admin role |
| G5 Easy to demo | A fresh clone reaches a completed test booking in 15 minutes or less using only the README |

## 3. Stakeholders and actors

| Actor | Needs |
|---|---|
| Visitor | Search dates, browse rooms, register |
| Guest (role `User`) | Book, pay, see and cancel own bookings, manage account |
| Hotel admin (role `Admin`) | Manage rooms and images, see and handle bookings |
| `Developer` role | Seeded today and treated like Admin on the admin site and like User on the guest site |
| Project owner | A current, credible demo |
| External: Stripe, Mailjet | Payment and refunds, email; each needs the owner's own account |
| Identity provider (Keycloak for now) | Registration, sign-in, passwords and roles |

## 4. Current-state feature inventory

"Looks OK" means no defect was seen in code; it has not been proven by running.

| Feature | Where | State | Evidence |
|---|---|---|---|
| Register (guest site) | WASM, API | Risky: client chooses role. Menu link broken | `HotelManagementSystem.Api/Controllers/AccountController.cs:108-114`; `HotelManagementSystem.BlazorWasm/Shared/NavMenu.razor:38` |
| Register (admin site) | Server, API | Risky: public page creates Admins | `HotelManagementSystem.BlazorServer/Models/ViewModels/UserRegistrationVm.cs:22` |
| Email confirmation, forgot and reset password | Both UIs, API | Looks OK; needs Mailjet. Emailed links always open the guest site | `AccountController.cs:118,337` |
| Email login and logout | Both UIs, API | Looks OK; weak policy (A7) | `AccountController.cs:50-104` |
| Facebook login | WASM, API | Risky: no token verification. Depends on a Facebook app | `AccountController.cs:155-204`; `wwwroot/fbInit.js:3` |
| Refresh session | API only | Unused by clients | `AccountController.cs:247` |
| Change password | API only | No screen | `AccountController.cs:406` |
| Room list and search dates | WASM | Partly broken: dates do not filter | `BlazorWasm/Pages/HotelRooms/IndexBase.cs:48-70` |
| Room details | WASM | Risky: dates weakly validated | `BlazorWasm/Pages/HotelRooms/RoomDetailsBase.cs:91-140` |
| Stripe checkout | WASM, API | Broken as committed: placeholder browser key; client sets amount | `BlazorWasm/wwwroot/StripePayment.js:2`; `Api/Controllers/StripePaymentController.cs:46` |
| Success and failed payment pages | WASM | Risky: success not verified | `BlazorWasm/Pages/Stripe/SuccessPaymentBase.cs:26-43` |
| Room create, edit, delete | Server | Partly working; no active or booked control | `BlazorServer/Pages/HotelRoom/CreateEdit.razor:29-93`; `Business/Persistence/HotelRepository.cs:47-61` |
| Room image upload | Server | Broken for larger files | `BlazorServer/Data/FileUpload.cs:31` |
| API documentation page | API | Looks OK; exposed in every environment | `Api/Startup.cs:117-131` |

Paths after the first mention are shortened; `Api`, `BlazorWasm` and `BlazorServer` mean the `HotelManagementSystem.*` project folders.

## 5. Defects

### 5.1 Reported defects, verified in source

| # | Status | Notes and evidence |
|---|---|---|
| 1 Anyone can become Admin | Confirmed | `AccountController.cs:106-114` |
| 2 Facebook impersonation | Confirmed | `AccountController.cs:159-196`. Password accounts are refused (187-203), but any Facebook user can be impersonated, and a confirmed account can be created for any unused email |
| 3 Client supplies user, cost, paid flag, amount | Confirmed | `RoomOrderController.cs:23-27`; `RoomOrderDetailsRepository.cs:16-19`; `StripePaymentController.cs:46` |
| 4 Any signed-in user can mark paid or booked | Confirmed | `RoomOrderController.cs:39-42`; `HotelRoomsController.cs:61-64` |
| 5 Permanent `IsBooked`, no date availability | Confirmed | `HotelRepository.cs:82-97`; `IndexBase.cs:48-56`. Only the details page button respects the flag (`RoomDetails.razor:163`) |
| 6 Mail credentials committed | Confirmed present; whether they are live was not tested | `Common/KeyVault.cs:5-7`. Also assume they are in git history |
| 7 Vulnerable and preview packages | Confirmed | AutoMapper 13.0.0, [GHSA-rvv3-g6hj-g44x](https://github.com/advisories/GHSA-rvv3-g6hj-g44x), fixed only in commercially licensed versions. Preview, alpha and rc packages in both Blazor `.csproj` files |
| 8 Search and failed-payment handling | Confirmed | `IndexBase.cs:60-66`; `RoomDetailsBase.cs:123-130`; `FailedPaymentBase.cs:12-17` |
| 9 Hard-coded URLs, Windows paths, extension-only upload | Confirmed | `BlazorServer/Startup.cs:44`; `BlazorWasm/Program.cs:20`; `FileUpload.cs:28,57`; `CreateEditBase.cs:157` |
| 10 Inactive hidden, deleted returned | Confirmed | `HotelRepository.cs:67,73` |
| 11 No history, cancellation, profile, admin views | Confirmed | No such pages or endpoints found |
| 12 Refresh unused, no change-password screen | Confirmed | No client references found |

### 5.2 Additional defects

| ID | Defect | Evidence |
|---|---|---|
| A1 | Public admin-site registration defaults the role to Admin | `UserRegistrationVm.cs:22` (BlazorServer) |
| A2 | Browser Stripe key is a literal placeholder, so checkout cannot complete | `StripePayment.js:2` |
| A3 | Upload uses the default read limit (about 500 KB), so typical photos fail | `FileUpload.cs:31` |
| A4 | Order creation accepts a nested room object, which may let any user insert rooms (verify by test) | `RoomOrderController.cs:23`; `RoomOrderDetailsRepository.cs:18` |
| A5 | Guest "Register" menu link points to `/register`; the page is `/registration` | `NavMenu.razor:38` |
| A6 | Server errors return full exception text to the caller | `Api/Middleware/ErrorLoggerMiddleware.cs:45` |
| A7 | No login lockout, 4-character minimum password, any-origin CORS, 30-day access tokens | `Startup.cs:42,78`; `AccountController.cs:52,464` |
| A8 | Stripe success address carries a literal placeholder instead of the session id | `StripePaymentController.cs:61` |
| A9 | Success page says "successfully booked" even after an error; fails if no stored order | `Success_payment.razor:17`; `SuccessPaymentBase.cs:28` |
| A10 | Admin cannot deactivate, reactivate or free a room | `CreateEdit.razor:29-93` |
| A11 | Past or reversed dates are accepted and charged as 1 night; shown total does not follow edited dates; page is left on a spinner after a checkout error | `RoomDetailsBase.cs:96-139`; `RoomDetails.razor:102` |
| A12 | Room list spins forever when there are no rooms | `HotelRooms/Index.razor:46,116` |
| A13 | Only roles are seeded; no admin user, sample rooms or automatic database setup | `Startup.cs:140-154` |
| A14 | Room rate, size and occupancy accept zero or negative values | `Business/DataModels/HotelRoomRequestDTO.cs:11-18` |
| A15 | Facebook status check on page load may fail if the login page was never opened (verify by test) | `fbInit.js:10-15`; `LoginBase.cs:95-101` |

## 6. Booking flow

### As-is

```mermaid
flowchart TD
  A[Pick dates] --> B[All active rooms listed, dates ignored]
  B --> C[Sign in, open room]
  C --> D[Browser computes amount]
  D --> E[Stripe session for that amount]
  E --> F[Browser saves unpaid order]
  F --> G{Stripe result}
  G -- cancel --> H[Unpaid order stays]
  G -- success page --> I[Browser marks order paid and room booked forever]
```

### To-be

```mermaid
flowchart TD
  A[Pick dates and guests] --> B[Only rooms free for those dates]
  B --> C[Sign in, open room]
  C --> D[System checks availability and computes price]
  D -- unavailable --> B
  D --> E[Pending booking holds the dates]
  E --> F{Payment}
  F -- verified by system with Stripe --> G[Confirmed, confirmation shown]
  F -- cancelled or hold lapses --> H[Expired, dates released]
  G --> I[Guest may cancel inside the window, refund is automatic]
  G --> J[Admin check-in then check-out]
  J --> K[Guest may review the stay]
```

## 7. Business rules (proposed, to be confirmed)

**Dates and availability**
- BR-1 Check-in is today or later (hotel local date). Check-out is at least 1 day after check-in. Maximum stay is 30 nights.
- BR-2 One room record is one physical room.
- BR-3 A room is unavailable if a blocking booking overlaps: existing check-in < requested check-out AND requested check-in < existing check-out. A check-in on another booking's check-out day is allowed.
- BR-4 Blocking statuses are Pending (hold not lapsed), Confirmed and Checked-in.
- BR-5 Inactive or deleted rooms cannot be searched or booked. Existing confirmed bookings remain and are shown to the admin.
- BR-6 Guest count must be from 1 to the room's occupancy.
- BR-7 If two guests request overlapping dates, only the first hold succeeds.

**Pricing**
- BR-8 Total = nights x nightly rate plus the hotel's tax percentage, in USD, calculated by the system and shown with tax separate. Amounts sent by the browser are ignored. No fees or discounts.
- BR-9 Rate, tax and cancellation window are fixed on the booking when it is created; later changes do not affect it.
- BR-10 Rate, occupancy and size must be greater than 0.

**Statuses and payment**
- BR-11 Allowed changes: Pending to Confirmed or Expired; Confirmed to Checked-in or Cancelled; Checked-in to Checked-out. Cancelled, Expired and Checked-out are final, except as in BR-14.
- BR-12 A Pending hold lasts 30 minutes.
- BR-13 A booking becomes Confirmed only when the system itself verifies with Stripe that the payment for that booking, for the exact amount, succeeded. Repeated notices change nothing. It works even if the guest closes the browser.
- BR-14 Exception: payment arrives after the hold lapsed. Confirm if the room is still free; otherwise refund it automatically and show it to the admin.

**Cancellation and stay**
- BR-15 A guest may cancel own Confirmed booking up to the end of the day N days before check-in (N set per hotel, default 2), with a full refund. Later, only an admin can cancel, also with a full refund.
- BR-16 Refunds are made automatically through Stripe, at most once. Failures are shown to the admin and can be retried.
- BR-17 Check-in is allowed from the check-in date until the day before check-out. Check-out is allowed only after check-in.

**Access**
- BR-18 Self-registration always gives only `User`. Other roles are granted in the identity provider.
- BR-19 A guest can see and change only own bookings. Only the system can set payment and refund status. Only admins can manage hotels, list all bookings, check in and check out; admins and `Developer` manage rooms.
- BR-20 Sign-in is delegated to a configured OAuth 2.0 / OpenID Connect provider and accepted only after its proof of identity is verified. The app stores no passwords.

**Existing data**
- BR-21 Old orders marked paid become Confirmed (past ones Checked-out); unpaid ones become Expired. The old permanent booked flag is ignored.
- BR-22 An existing account is linked to a provider identity only when the provider has verified the matching email.

**Added features**
- BR-23 Each room belongs to one hotel, which has its own time zone, tax percentage and cancellation window. Admin manages all hotels. Existing rooms go to a default hotel.
- BR-24 Email is optional. Confirmation and cancellation each send one message; failure never changes a booking.
- BR-25 A guest may post one review (1 to 5 stars and text) per checked-out stay; Admin can hide it.
- BR-26 The admin dashboard shows occupancy and revenue from Confirmed, Checked-in and Checked-out stays.

## 8. Scope and priority

Must, Should and Added are the single release, delivered in the slices listed in [requirements.md](requirements.md) section 6.

### Must
| ID | Item | Rationale |
|---|---|---|
| M1 | Move to the latest .NET with supported, non-preview, advisory-free packages | Main request (G1) |
| M2 | Close security flaws (1-4, 6, A1, A4, A6, A7) | A demo that can be taken over is not usable (G4) |
| M3 | Date-based availability and date validation (BR-1 to BR-7) | Without it, booking does not work |
| M4 | Server-side price and verified payment with booking statuses (BR-8 to BR-14) | Money and status must be trustworthy |
| M5 | Fix remaining broken features (8-10, A2, A3, A5, A8-A12, A14, A15) | "All available features working" (G2) |
| M6 | Runnable demo: setup guide, database setup, seeded demo users, hotels and rooms, own keys supplied outside source | G5 |
| M7 | Automated tests for booking, pricing, payment and access rules | Proves the upgrade broke nothing |

### Should
| ID | Item | Rationale |
|---|---|---|
| S1 | My bookings and cancellation | Obvious gap for guests |
| S2 | Admin booking list with check-in, check-out, cancel, refund status | Admin otherwise cannot see any sale |
| S3 | Profile with link to the provider account page, sessions that renew or expire cleanly | Finishes capability that already half exists |
| S4 | Filter results by guests and maximum price | Cheap, makes search useful |

### Added (user decision)
| Item | Note |
|---|---|
| Provider-neutral OAuth 2.0 sign-in with Keycloak, replacing app accounts and Facebook | Story group ID |
| Run everything in Docker on the shared Infrastructure services | DK |
| Multiple hotels; tax per hotel | HT, TX |
| Automated refunds | RF |
| Booking confirmation and cancellation email | EM; needs mail keys to deliver |
| Room types and amenities | AM; one room record stays one physical room |
| Reviews from checked-out guests | RV |
| Dashboard with occupancy and revenue | DB |
| CI with GitHub Actions | CI |
| Visual redesign of both sites, same frameworks | UX |

### Out of scope
Not yet raised with the user: multiple currencies or languages, seasonal pricing, coupons, date changes to a booking, native mobile apps, housekeeping, channel managers. Also remote deployment and hosting, as no target is named.

## 9. Dependencies, risks and assumptions

**Dependencies**
- Owner's Stripe test keys and, later, Mailjet keys.
- Docker and the shared SQL Server and Keycloak in `D:\GitHubRepos\Infrastructure`, plus an app realm added there.
- A way for Stripe results to reach the system, including on a developer machine.
- .NET 11 SDK and container images (Dockerfiles are pinned to 8.0).

**Risks**
- Committed mail credentials remain in history even after removal. The user says they no longer work; confirm they are revoked.
- Without mail, the provider cannot send verification or reset emails, so existing users cannot link accounts unless marked verified by hand.
- The release has grown considerably; deliver it in slices.
- .NET 11 is a two-year Standard Term Support release; .NET 10 is the long-term release, with support to November 2028 ([search source](https://devblogs.microsoft.com/dotnet/dotnet-8-9-end-of-support/)). Confirm both dates on the [support policy](https://dotnet.microsoft.com/platform/support/policy).
- No tests exist, so upgrade regressions could go unnoticed. Record current behaviour by running it before changing it.
- The browser checkout method in use may no longer be supported by current Stripe libraries (needs confirmation).
- The guest site depends on the server-side data library, so upgrade changes there affect both.
- Old "paid" records cannot be trusted, because any user could set them.
- The working tree already has uncommitted changes (API settings, solution file format). They must not be overwritten. Settings values were not reviewed for this analysis.

**Assumptions**
- The application is a demo with no live customers or real payments.
- The two-site split (guest and admin) stays.
- Existing features are kept, except Facebook login; account features move to the identity provider.
- All business rules in section 7 are proposals; the code does not define them.

## 10. Open questions

| ID | Question | Recommended default |
|---|---|---|
| Q1 | Is "demo project" this repository, or a separate reference or live demo? | This repository. Ask for a link if there is another |
| Q2 | .NET 11 (latest) or .NET 10 (long-term support)? | .NET 11, as "latest" was requested |
| Q3 | Keep Facebook login? | Answered: remove; use OAuth 2.0 providers (BR-20) |
| Q4 | AutoMapper's fixed versions need a commercial or reciprocal licence. Acceptable? | Remove the dependency |
| Q5 | Are the committed mail credentials yours and live? | Answered: they no longer work; new keys later. Rewriting history needs separate approval |
| Q6 | Is there existing data to preserve? | Preserve accounts and rooms; apply BR-21 |
| Q7 | Cancellation policy and refunds? | BR-15 and BR-16 (automatic refunds) |
| Q8 | Currency, tax and hotel time zone? | USD; tax and time zone per hotel |
| Q9 | Should registration require email confirmation when no mail service is configured? | No until mail keys exist; it is a provider setting. Linking still needs a verified email |
| Q10 | Keep the `Developer` role? | Keep as is; give it no new powers |

None of these blocks starting M1. Q4 and Q6 should be answered before the related work. Further questions are in [requirements.md](requirements.md) section 13.
