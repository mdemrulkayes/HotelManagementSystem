# Requirements: Hotel Reservation System modernization

Date: 2026-12-22, revision 2 (scope change by the user). Source: [business-analysis.md](business-analysis.md) (BR-n, defects 1-12 and A1-A15 refer to it). Behaviour only; design is decided elsewhere. Nothing here has been built or run.

## 1. Scope

One release: move to .NET 11, make existing features work, fix the security defects and add the features below. Delivery is in slices (section 6).

User decisions:

1. Facebook login is removed. Sign-in uses standard OAuth 2.0 / OpenID Connect; providers are added or swapped by configuration. Keycloak is the current provider.
2. The committed Mailjet keys no longer work. Keys will be supplied later, so email is optional.
3. Now in scope: admin dashboard, booking emails, reviews, room types and amenities, CI, automated refunds, taxes, multiple hotels, visual redesign, running everything in Docker locally.
4. Apps and databases always run in Docker and reuse the shared services in `D:\GitHubRepos\Infrastructure`. The app repository defines no copies of them.

## 2. Assumptions

All are **pending user confirmation**. IDs are stable.

| ID | Assumption |
|---|---|
| AS-1 | "Demo project" means this repository. |
| AS-2 | Target is .NET 11 (Standard Term Support). |
| AS-3 | The admin site stays Blazor Server and the guest site Blazor WebAssembly, redesigned without changing framework. |
| AS-4 | Withdrawn (Facebook kept). |
| AS-5 | AutoMapper is removed. |
| AS-6 | Existing accounts, rooms and bookings are preserved. |
| AS-7 | Full refund for cancellation inside the hotel's window (default 2 days before check-in), made automatically through Stripe. |
| AS-8 | All prices are USD. Each hotel has its own time zone and one tax percentage. |
| AS-9 | Withdrawn (app-managed email confirmation). See AS-16. |
| AS-10 | The `Developer` role is kept and gains no new powers. |
| AS-11 | Registration, passwords, reset, email verification, lockout and password change belong to the identity provider. The app's own screens and token-issuing endpoints for them are removed, and the app stores no passwords. The profile page covers app-owned data and links to the provider's account page. |
| AS-12 | An existing account is linked to a provider identity on first sign-in only when the provider reports the email as verified. Passwords are not migrated; existing users register or reset once. |
| AS-13 | Roles come from a configurable provider claim. Self-registration gives only `User`. Demo users exist in the Keycloak realm. |
| AS-14 | Admin manages all hotels; there is no per-hotel staff. Existing rooms move to one default hotel. |
| AS-15 | Tax is shown separately and stored on the booking when it is made. |
| AS-16 | Until mail keys are supplied, the realm does not require email verification, and reset-by-email is unavailable. *Amendment, approved at Gate 2 (2026-12-23):* the shared local Mailpit inbox counts as configured mail, so the local realm requires email verification and offers reset by email; one setting turns both off. |
| AS-17 | Refunds are full, automatic, and retryable by Admin when they fail. |
| AS-18 | One review per checked-out booking, by its guest: 1 to 5 stars and text. Admin can hide it. |
| AS-19 | CI is GitHub Actions running build and test. |
| AS-20 | "Deployment" means running locally in Docker. No remote host has been named. |

## 3. Functional requirements

"Today" and all booking dates are calendar dates in the time zone of the room's hotel.

| ID | Rule | Source |
|---|---|---|
| FR-1 | **Dates.** Check-in is today or later. Check-out is 1 to 30 nights after check-in. Guests number from 1 to the room's occupancy. One room record is one physical room. | BR-1, BR-2, BR-6 |
| FR-2 | **Overlap.** A blocking booking makes a room unavailable when existing check-in < requested check-out and requested check-in < existing check-out. Same-day turnover is therefore allowed. | BR-3 |
| FR-3 | **Blocking** bookings are Pending with an unlapsed hold, Confirmed and Checked-in. Inactive and deleted rooms, and rooms of inactive hotels, are never offered. | BR-4, BR-5 |
| FR-4 | **Concurrency.** Of simultaneous overlapping requests for a room, exactly one gets a hold. A guest who repeats checkout for the same room and dates while holding it resumes that booking. | BR-7 |
| FR-5 | **Price.** Subtotal = nights x nightly rate. Tax = subtotal x hotel tax percentage, rounded half-up to the cent. Total = subtotal + tax, USD. The system computes them and fixes rate, tax percentage, amounts and cancellation window on the booking when created. Client-supplied amounts, identity and statuses are ignored. | BR-8, BR-9 |
| FR-6 | **Hold.** A Pending booking holds its dates for 30 minutes. It becomes Expired when the hold lapses or the guest cancels checkout. | BR-12 |
| FR-7 | **Confirmation** happens only after the system itself verifies with Stripe a successful payment for that booking and exact amount. It happens once and does not need the guest's browser. | BR-13 |
| FR-8 | **Late payment** on an Expired booking: confirm it if the room is offerable (FR-3), check-in is not past and the dates are free. Otherwise it stays Expired and is refunded automatically. | BR-14 |
| FR-9 | **Cancellation.** With window N days (from the booking), a guest may cancel an own Confirmed booking while today <= check-in minus N. Afterwards only an Admin can. Every cancellation of a paid booking starts a full refund. | BR-15 |
| FR-10 | **Stay.** An Admin may check in a Confirmed booking when check-in <= today < check-out, and may check out a Checked-in booking at any time after check-in. A booking never checked in stays Confirmed until an Admin cancels it. | BR-17 |
| FR-11 | **Sign-in** is delegated to a configured OAuth 2.0 / OpenID Connect provider. A person is identified by provider and subject, never by email alone. The API accepts only valid tokens issued for it by a configured provider. | BR-20 |
| FR-12 | **Roles** come from a configurable claim. A signed-in person with no recognised role is a `User`. Roles are granted only in the provider. | BR-18 |
| FR-13 | **Account linking** follows AS-12. An account already linked to another identity of the same provider is not relinked. | BR-22 |
| FR-14 | **Refunds** are Stripe refunds of no more than what Stripe shows was paid. A booking is never refunded twice. Refunded is recorded only after Stripe confirms. | BR-16 |
| FR-15 | **Hotels.** A room belongs to one hotel. A hotel has name, address, time zone, tax percentage (0-100), cancellation window (0-365 days, default 2) and active state. | BR-23 |
| FR-16 | **Email** is optional. One message is due on confirmation and one on cancellation. Sending or failing to send never changes a booking. | BR-24 |
| FR-17 | **Reviews** follow AS-18. Hidden reviews are neither shown nor counted. | BR-25 |
| FR-18 | **Dashboard** for a chosen period and hotel or all: occupancy = booked room-nights (Confirmed, Checked-in, Checked-out) / (currently active rooms x days); revenue = nightly rate of those room-nights, tax shown separately. Cancelled and Expired are excluded. | BR-26 |

### Booking status transitions

| From | To | Trigger |
|---|---|---|
| (new) | Pending | Guest starts checkout |
| Pending | Confirmed | Verified payment (FR-7) |
| Pending | Expired | Hold lapses or checkout cancelled |
| Expired | Confirmed | Late verified payment, room free (FR-8) |
| Confirmed | Checked-in | Admin |
| Confirmed | Cancelled | Guest inside window, or Admin |
| Checked-in | Checked-out | Admin |

No other change is allowed. Cancelled and Checked-out are final. Refund state is separate: None, Refund pending, Refunded, Refund failed.

## 4. Roles and permissions

| Action | Visitor | User | Developer | Admin |
|---|---|---|---|---|
| Search rooms, read reviews | Yes | Yes | Yes | Yes |
| View room details on guest site | No | Yes | Yes | No |
| Book and pay; view and cancel own bookings; review own stay | No | Yes | Yes | No |
| Own profile | No | Yes | Yes | Yes |
| Create, edit, delete, activate rooms and images, including their type and amenities | No | No | Yes (as today) | Yes |
| Manage hotels, room types, amenities | No | No | No | Yes |
| All bookings, check in/out, cancel any, retry refunds | No | No | No | Yes |
| Dashboard, hide reviews, email status | No | No | No | Yes |
| Set payment or refund status | Nobody; system only | | | |
| Register, reset password, verify email, grant roles | In the identity provider only | | | |

The admin site admits Admin and Developer only.

## 5. User stories and acceptance criteria

Withdrawn IDs are not reused.

### M1: Supported platform

**US-M1-1** As the project owner, I want the demo on a current supported platform, so that it receives security fixes.

- **AC-M1-01** Given a clean clone with the .NET 11 SDK, when the solution is built, then every project targets .NET 11 and the build has 0 errors.
- **AC-M1-02** Given the restored solution, when packages (including transitive) are audited, then there are 0 High or Critical advisories, 0 preview, alpha or rc packages, and no AutoMapper.
- **AC-M1-03** Given the provided container definitions, when the images are built and started with valid configuration, then each app starts on .NET 11 and serves its first page.

### M2: Security

**US-M2-1** As the hotel owner, I want only authorised people to act, so that nobody can take over the demo or another account.

- AC-M2-01, AC-M2-02: withdrawn (app sign-up and admin registration; see AC-ID-04).
- **AC-M2-03** Given each protected action in section 4, when a disallowed role or anonymous caller attempts it directly, bypassing the screens, then it is refused and no data changes. This includes any way to mark a booking paid or refunded.
- **AC-M2-04** Given guest A, when A requests or changes guest B's booking, review or profile by identifier, then the response is "not found" and nothing changes.
- **AC-M2-05** Given a checkout request carrying a different user, amount, tax, paid flag, status or nested room data, when processed, then those values have no effect and no room is created or changed.
- AC-M2-06, AC-M2-07: withdrawn (Facebook).
- AC-M2-08, AC-M2-09: withdrawn (lockout and password rules; see AC-ID-09).
- **AC-M2-10** Given an unhandled failure, such as the database being unavailable, when any app or endpoint responds, then the user sees a generic message with a reference id, with no exception text or stack trace, and the log holds the details under that id.
- **AC-M2-11** Given a browser origin not configured as a guest site, when it calls the API, then the cross-origin request is refused.
- **AC-M2-12** Given the working tree, when scanned for secrets, then there are 0 real credentials in source or committed settings.

### ID: Sign-in through an identity provider

**US-ID-1** As a person using either site, I want to sign in through my identity provider, so that I need no separate app password.

- **AC-ID-01** Given either site, when Sign in or Register is chosen, then the provider's page opens and on success the person returns, signed in, to the page they left; Sign out ends both the app and provider sessions. *Amendment, approved at Gate 2 (2026-12-23):* Sign in is offered on either site, Register on the guest site only; the provider's page may offer registration, which gives only `User`.
- **AC-ID-02** Given a second standard provider added by configuration only (address, client, role claim), when the app restarts, then people can choose it and sign in; removing Keycloak's entry removes it. No code change is needed.
- **AC-ID-03** Given a token that is missing, altered, expired, for another audience or from an unconfigured issuer, or a forged sign-in return, then access is refused.
- **AC-ID-04** Given the role claim, then its roles apply at the next sign-in or renewal; a self-registered or role-less person is only `User`, whatever the registration request contains.
- **AC-ID-05** Given an existing app account, when its owner first signs in with a provider-verified matching email, then they see their previous bookings and no duplicate account is created.
- **AC-ID-06** Given a matching email that is unverified, or an account already linked to a different identity of that provider, then nothing is linked, no old data is shown and a message explains why.
- **AC-ID-07** Given the upgraded app, then it has no registration, password, reset, confirmation, token-issuing or Facebook screens or endpoints ("not found"), loads no Facebook script, and stores no password.
- **AC-ID-08** Given the provider is unreachable, when someone signs in, then a clear message appears and anonymous room browsing still works.
- **AC-ID-09** Given the supplied Keycloak realm, then self-registration is on, passwords need 8+ characters with upper, lower, digit and symbol (proposed), 5 failed attempts lock the account for 15 minutes (proposed), and while mail is not configured no screen promises an email.
- **AC-ID-10** *(added by the user, 2026-12-23)* Given Google keys are configured, when a person chooses Google on the Keycloak sign-in page, then they return signed in with role `User` and their Google name and email, on the guest site; on the admin site they get in only if an administrator has given them a staff role in Keycloak. A first Google sign-in whose email matches an existing Keycloak account is joined to it only after the person proves they own that account. Given no Google keys, then no Google button is shown and every other sign-in works.

### DK: Shared Docker environment

**US-DK-1** As a developer, I want one way to run everything in containers, so that I reuse the shared services.

- **AC-DK-01** Given the Docker engine is stopped, when the documented start steps run, then the engine starts, only the needed shared profiles (`mssql`, `keycloak`) are started if not already running, and the apps and database work. *Amendment, approved at Gate 2 (2026-12-23):* the needed profiles are `mssql`, `keycloak` and `mail`.
- **AC-DK-02** Given the app repository, then its container definitions declare no SQL Server or Keycloak, join the shared network, and use the app's own database and Keycloak realm; other applications' data is untouched.
- **AC-DK-03** Given the running containers, when a browser signs in through `http://localhost:8180` and the API validates it while reaching Keycloak at `http://keycloak:8080`, then sign-in succeeds; data and images survive an app container rebuild.

### M3: Availability and dates

**US-M3-1** As a guest, I want to see only rooms free for my dates, so that I can book with confidence.

- **AC-M3-01** Given check-in before today, check-out on or before check-in, more than 30 nights, a missing date or guests below 1, when searching or checking out (including by direct request), then it is rejected with a message naming the field and nothing is saved.
- **AC-M3-02** Given check-in today and check-out 1 night, or 30 nights, later, when searching, then the dates are accepted.
- **AC-M3-03** Given a blocking booking from day 10 to day 13, when searching 9-11, 11-12, 12-14 or 9-14, then the room is absent.
- **AC-M3-04** Given the same booking, when searching 8-10 or 13-15, then the room is offered.
- **AC-M3-05** Given only Expired, Cancelled or Checked-out bookings on the dates, when searching, then the room is offered, whatever its old "booked" flag says.
- **AC-M3-06** Given an inactive or deleted room, when searching, opening its address or checking out, then it is unavailable or "not found"; its existing bookings remain visible to Admin.
- **AC-M3-07** Given two guests checking out overlapping dates for one room at the same moment, then exactly one gets a payment page and the other is told the room is no longer available, with no booking made for them.
- **AC-M3-08** Given no room matches, or no rooms exist, when the list loads, then an empty-state message appears and no spinner remains.

### M4: Price and payment

**US-M4-1** As a guest, I want to pay the correct price and get a reliable confirmation, so that my room is secured.

- **AC-M4-01** Given a rate of 120.50, 3 nights and 10% tax, when the guest changes dates and checks out, then the page shows subtotal 361.50, tax 36.15 and total 397.65 USD for the current dates and Stripe is asked for exactly 397.65.
- **AC-M4-02** Given a Pending booking, when an Admin changes the room rate, then the booking total is unchanged.
- **AC-M4-03** Given checkout starts, then a Pending booking blocks the dates for 30 minutes; after that with no payment it is Expired and the room is searchable again.
- **AC-M4-04** Given the guest cancels on the payment page, when returned to the site, then the booking is Expired, the dates are free and a "payment not completed" message offers a way back to the room.
- **AC-M4-05** Given a successful payment and a closed browser, when Stripe's result reaches the system, then the booking is Confirmed.
- **AC-M4-06** Given a Confirmed booking, when the same result arrives again, including at the same time, or the success page is reloaded, then there is still one booking and one confirmation, with no further change.
- **AC-M4-07** Given a forged or unverifiable notice, an unpaid session, a wrong amount or an unknown booking, when processed, then nothing is Confirmed and the event is logged.
- **AC-M4-08** Given a payment arriving after expiry, when FR-8 conditions hold, then it is Confirmed; when another booking has taken the dates, then it stays Expired, a full refund is started, Admin sees it and the guest is told.
- **AC-M4-09** Given the success page is opened before verification, by a direct visit, with another user's session, or with nothing stored in the browser, then it never claims success for an unconfirmed booking; it shows pending or "not found" without an error or endless spinner.
- **AC-M4-10** Given Stripe is unreachable or unconfigured, when the guest checks out, then an error appears, the page stays usable, no payment is recorded and no hold remains.

### HT: Multiple hotels

**US-HT-1** As an Admin, I want to run several hotels, so that each has its own rooms and rules.

- **AC-HT-01** Given valid details, when an Admin creates, edits or deactivates a hotel, then it applies to guest search; a duplicate name, unknown time zone or out-of-range tax or window is rejected.
- **AC-HT-02** Given several hotels, when a guest searches one or all, then results show their hotel; inactive hotels' rooms are absent while their bookings remain visible to Admin.
- **AC-HT-03** Given hotels in different time zones at a moment where their dates differ, then date validity, cancellation and check-in are judged by each hotel's own date.
- **AC-HT-04** Given a room, then it has exactly one hotel, names are unique within a hotel only, and a room with bookings cannot move to another hotel.

### TX: Tax

**US-TX-1** As a guest, I want tax shown separately, so that I know what I pay.

- **AC-TX-01** Given any price display (room details, checkout, My bookings, admin list, confirmation email), then subtotal, tax and total agree; a 0% hotel shows zero tax.
- **AC-TX-02** Given an existing booking, when the hotel's tax or cancellation window changes, then that booking keeps its original amounts and window.

### M5: Existing features work

**US-M5-1** As a visitor or guest, I want to sign in and search, so that I can use the site.

- AC-M5-01 to AC-M5-05: withdrawn (app registration, confirmation, reset; see US-ID-1).
- **AC-M5-06** Given either site, when signing in and then out, then protected pages open and afterwards require sign-in.
- AC-M5-07: withdrawn (Facebook).
- **AC-M5-08** Given the guest home page, when valid dates are searched, then the room list shows with those dates carried to room details; opening details without a prior search uses today and 1 night without error.

**US-M5-2** As an Admin, I want to manage rooms and images, so that guests see correct information.

- **AC-M5-09** Given valid details, a hotel, a type and at least one image, when an Admin creates or edits a room, then the change appears in the admin list and on the guest site.
- **AC-M5-10** Given a missing name, details, hotel or type, a duplicate name within the hotel (ignoring case and outer spaces), rate, size or occupancy of 0 or less, a rate with more than 2 decimals, or no images, when saving, then it is rejected with a field message and nothing changes.
- **AC-M5-11** Given two people editing the same room, when the second saves after the first, then the second is told the room changed and must reload; the first change is kept.
- **AC-M5-12** Given a room, when an Admin confirms deletion, then it leaves the admin list and guest search and its bookings are kept; cancelling the confirmation changes nothing.
- **AC-M5-13** Given a room, when an Admin deactivates or reactivates it, then it stays in the admin list with its state shown and leaves or returns to guest search.
- **AC-M5-14** Given a .jpg, .jpeg or .png of up to 5 MB (proposed), when uploaded, then it displays on both sites after restart; a larger file, another type, or a renamed non-image is rejected with a reason.
- **AC-M5-15** Given a saved room, when images are removed and the edit saved, then they are gone; when the edit is abandoned, then they are still shown.

**US-M5-3** As a developer, I want the API reference, so that I can explore the demo.

- **AC-M5-16** Given local development, when the API documentation address is opened, then it lists the endpoints and allows trial calls authorised through the provider; in any other environment it is unavailable unless explicitly enabled.

### AM: Room types and amenities

**US-AM-1** As a guest, I want to know a room's type and amenities, so that I can choose.

- **AC-AM-01** Given an Admin, when adding, renaming or deleting a type or amenity, then it applies everywhere; blank or duplicate names and deleting one in use are rejected.
- **AC-AM-02** Given a room with one type and any number of amenities, then lists and details show them.
- **AC-AM-03** Given a type and amenities selected as filters, then only rooms of that type having all selected amenities show, with dates and other filters kept.

### S4: Filters

**US-S4-1** As a guest, I want to filter by guests and price, so that results suit me.

- **AC-S4-01** Given available rooms, when guests = N and maximum nightly rate = P (before tax) are applied, then only rooms with occupancy >= N and rate <= P show, with dates kept.
- **AC-S4-02** Given no match, then an empty state offers to clear filters; a non-numeric or non-positive value is rejected with a message.

### S1: My bookings

**US-S1-1** As a guest, I want to see and cancel my bookings, so that I can manage my stay.

- **AC-S1-01** Given a signed-in guest, when opening My bookings, then only own bookings show with hotel, room, dates, amounts, status and refund state, newest first; with none, an empty-state message shows.
- **AC-S1-02** Given a Confirmed booking inside its cancellation window, when the guest confirms cancellation, then it is Cancelled, the dates are free and a refund starts.
- **AC-S1-03** Given a booking past its window, or a status other than Confirmed, when the guest tries to cancel (including by direct request), then it is refused with a reason.

### S2: Admin bookings

**US-S2-1** As an Admin, I want to see and handle all bookings, so that I can run arrivals and departures.

- **AC-S2-01** Given bookings exist, when an Admin opens the list, then each shows guest, hotel, room, dates, amounts, status and refund state, filterable by hotel and status; migration conflicts are marked; an empty result shows a message.
- **AC-S2-02** Given a booking, when an Admin checks in or out within FR-10, then the status changes; outside those conditions it is refused with a reason.
- AC-S2-03: withdrawn (manual refunds; see US-RF-1). Admin cancellation is covered by AC-RF-01.
- **AC-S2-04** Given two actions on one booking at the same moment (for example guest cancel and admin check-in), then one succeeds and the other is told the status changed.

### RF: Automated refunds

**US-RF-1** As a guest and Admin, I want refunds made automatically, so that money is returned without manual work.

- **AC-RF-01** Given a paid Confirmed booking cancelled by its guest inside the window or by an Admin at any time, then it is Cancelled, a full refund is requested, and it shows Refunded once Stripe confirms.
- **AC-RF-02** Given Stripe rejects the refund, is unreachable or shows no payment, then the cancellation stands, the booking shows Refund failed with a reason, and Admin can retry.
- **AC-RF-03** Given repeated or simultaneous cancels or retries, or a refund already made in the Stripe console, then money is returned at most once and the state ends as Refunded.

### EM: Booking emails

**US-EM-1** As a guest, I want email about my booking, so that I have a record.

- **AC-EM-01** Given mail is configured, when a booking becomes Confirmed, then exactly one email with hotel, room, dates and amounts is sent to the guest, however often payment notices repeat.
- **AC-EM-02** Given mail is configured, when a booking is Cancelled, then exactly one email states the cancellation and refund amount.
- **AC-EM-03** Given mail is unconfigured or failing, then booking and cancellation still succeed, the event is logged, and Admin sees that sending is off or failed; adding keys through configuration enables sending without code change.

### S3: Account and session

**US-S3-1** As a signed-in person, I want to manage my account, so that it stays correct.

- **AC-S3-01** Given the profile screen on either site, then name and email from the provider are read-only, phone can be saved and persists, and a link opens the provider's account page.
- AC-S3-02: withdrawn (change password moves to the provider).
- **AC-S3-03** Given an active session whose access expires, when the user acts, then it renews without re-entering credentials, within the provider's session lifetime.
- **AC-S3-04** Given a signed-out, expired or revoked session, or a disabled user, when renewal is attempted, then it fails and the user is asked to sign in with a message.

### RV: Reviews

**US-RV-1** As a guest, I want to review my stay and read others, so that I can share and choose.

- **AC-RV-01** Given an own Checked-out booking without a review, when 1 to 5 stars and 1 to 1000 characters of text (proposed) are submitted, then the review appears on the room with the guest's first name.
- **AC-RV-02** Given another status, another guest's booking, a second review or invalid values, then it is refused; markup in text is shown as plain text.
- **AC-RV-03** Given a room's reviews, then details show them and the average rating, or "no reviews"; when an Admin hides or restores one, it leaves or returns to both.

### DB: Dashboard

**US-DB-1** As an Admin, I want occupancy and revenue, so that I can see how hotels perform.

- **AC-DB-01** Given 2 active rooms, a 10-day period and one Confirmed booking of 3 nights inside it at 100.00 with 10% tax, then occupancy is 15%, revenue 300.00 and tax 30.00; nights outside the period and Cancelled or Expired bookings are not counted.
- **AC-DB-02** Given a hotel filter and period, then figures follow them (default: all hotels, current month); with no rooms or bookings, zeros or an empty state show without error.

### UX: Redesign

**US-UX-1** As any user, I want a clear responsive design, so that I can use both sites on any screen size.

- **AC-UX-01** Given widths of 360, 768 and 1440 pixels, when each screen of both sites is used, then there is no page-level horizontal scroll and every action is reachable.
- **AC-UX-02** Given each screen, when scanned by an automated accessibility checker, then there are 0 serious or critical violations; search to payment and room management can be completed by keyboard alone with visible focus.
- **AC-UX-03** Given any screen that loads or submits data, then it shows loading, empty, success and error states as they apply, never an endless spinner, and repeat submits are prevented.

### M6: Runnable demo

**US-M6-1** As a new user of the repository, I want guided setup, so that I can demo it quickly.

- **AC-M6-01** Given a fresh clone, the Infrastructure repository and own Stripe test keys, when the README is followed, then a test booking is Confirmed within 15 minutes (proposed, excluding image downloads), with addresses and keys changed only through configuration.
- **AC-M6-02** Given an empty database and realm, when setup runs twice, then there exist once each: demo users for Admin and User, 2 hotels, at least 3 rooms with types, amenities and images. Demo passwords are set locally and not committed.
- **AC-M6-03** Given missing database or identity-provider configuration, when starting, then a message names the setting without printing values; missing Stripe or mail settings do not stop startup.
- **AC-M6-04** Given an existing database from the current version, when upgraded, then all rules in section 7 hold.

### M7: Automated tests

**US-M7-1** As the project owner, I want automated tests, so that changes do not break booking or access rules.

- **AC-M7-01** Given a clean clone without Stripe or mail credentials, when the documented test command runs, then all tests pass with no calls to those services.
- **AC-M7-02** Given the test suite, then it covers FR-1 to FR-18, every denied cell in section 4, and the concurrency cases AC-M3-07, AC-M4-06, AC-S2-04 and AC-RF-03.

### CI: Continuous integration

**US-CI-1** As the project owner, I want each change checked, so that breakage is visible.

- **AC-CI-01** Given a push or pull request to `main`, then GitHub Actions builds the solution and runs the tests without owner credentials.
- **AC-CI-02** Given a build error, failing test or High or Critical package advisory, then the run fails; logs contain no secrets.

## 6. Delivery slices

Each slice is usable and testable on its own, ships its tests (M7) and applies US-UX-1 to the screens it touches. Existing features keep working between slices.

| Slice | Delivers | Criteria groups |
|---|---|---|
| 1 Platform | .NET 11 on shared Docker services, existing features still running, CI, new look for shell pages | M1, DK-01, DK-02, CI, M2-10 to 12, M7-01 |
| 2 Identity | Provider sign-in, roles, account linking, profile | ID, DK-03, M2-03, M2-04, M5-06, M5-16, S3, DM-1, DM-5, DM-7 |
| 3 Catalogue | Hotels, types, amenities, room management | HT-01, HT-02, HT-04, AM, M5-09 to 15, S4 |
| 4 Booking and payment | Availability, holds, tax, verified payment, booking upgrade | M3, M4 (except the refund part of M4-08), TX, HT-03, M2-05, M5-08 |
| 5 Booking lifecycle | My bookings, admin bookings, refunds, emails | S1, S2, RF, EM, M4-08 |
| 6 Insight and release | Reviews, dashboard, setup guide, full accessibility pass | RV, DB, UX, M6, M7-02 |

Slice 1 is not safe to expose: security defects remain until slices 2 and 4.

## 7. Data migration

| ID | Requirement |
|---|---|
| DM-1 | No account, room, image or booking record is lost. Passwords and old sessions are not carried over (AS-11, AS-12). |
| DM-2 | Old paid orders become Checked-out when check-out is today or earlier, otherwise Confirmed. Unpaid ones become Expired. Totals, dates and guest details are kept, with tax recorded as zero. (BR-21) |
| DM-3 | The old permanent "booked" flag has no effect. |
| DM-4 | Migrated Confirmed bookings that overlap, and records with check-out not after check-in, are kept, listed in an upgrade report and marked for Admin review. None is changed silently. |
| DM-5 | Old roles grant nothing by themselves. The upgrade report lists old Admin and Developer accounts so the owner can grant roles in the provider. |
| DM-6 | The guide requires a backup first. A failed upgrade reports the failing step and can be recovered from that backup; running a completed upgrade again changes nothing. |
| DM-7 | Old Facebook accounts are kept and can be linked by verified email like any other. Their Facebook id grants no access. |
| DM-8 | Existing rooms move to one default hotel (time zone configured, tax 0, window 2 days), type "Standard", no amenities. Existing bookings get window 2 days. |

## 8. Data kept

- Account: name, email, phone, linked provider and subject. No passwords or renewal credentials.
- Hotel: fields in FR-15. Room: hotel, type, amenities, name, details, size, occupancy, rate, active and deleted state, images, who and when.
- Booking: guest account, name and email, room, dates, guest count, nightly rate, tax percentage, subtotal, tax, total, cancellation window, status, refund state and reason, payment and refund references, email outcome, hold expiry and status-change times with actor. Migrated records may lack guest count and rate.
- Review: booking, stars, text, date, hidden state.
- Card data is never received or stored by the system.

## 9. Non-functional requirements

Numeric targets are proposed and pending confirmation.

| ID | Requirement |
|---|---|
| NFR-1 | Security: traffic is HTTPS outside local development. The app stores no passwords. Expired or altered tokens stop working. |
| NFR-2 | Privacy: logs contain no passwords, tokens, keys or card data. Reviews show first name only. |
| NFR-3 | Accessibility: all screens of both sites meet WCAG 2.2 AA. |
| NFR-4 | Performance: with 5 hotels, 100 rooms and 10,000 bookings on a developer machine, search, booking lists and dashboard respond within 2 seconds at the 95th percentile. |
| NFR-5 | Logging: refused access, account linking, booking and refund status changes, payment notices and email or payment failures are logged with time and reference ids. |
| NFR-6 | Configuration: secrets and environment-specific values, including providers, come from outside source control; samples hold placeholders only. |
| NFR-7 | Portability: apps run in Linux containers; no setting or stored path assumes a drive or Windows path separator. |
| NFR-8 | Availability: no uptime target. Failure of Stripe or mail does not stop unrelated features; provider failure stops sign-in only (AC-ID-08). |

## 10. External dependencies and verification

| Dependency | Criteria needing it | Verification without owner credentials | Still needs owner input |
|---|---|---|---|
| Docker and `D:\GitHubRepos\Infrastructure` (SQL Server, Keycloak) | DK, ID, M6 | Runs locally; no owner credentials | None |
| App realm in Keycloak (imported from the Infrastructure repository, which is changed separately; an existing realm is not re-imported). *Amendment, approved at Gate 2 (2026-12-23):* the realm file belongs to this repository and its start script applies it, also to an existing realm | ID, AC-M6-02 | Real local Keycloak | None |
| Second identity provider | AC-ID-02 | A second realm or stand-in provider | A real third-party provider, if one is wanted |
| Stripe (test mode) | M4, RF | Stand-in provider and locally signed notices | One real payment and refund, notice delivery to a developer machine |
| Mailjet (keys pending) | EM; verification and reset mail in the provider | Capture outgoing app mail; mail-off behaviour | Real delivery, provider verification and reset emails |
| GitHub Actions | CI | None; needs the changes pushed | Approval to push |

Anything not run against the real service must be reported as not verified.

## 11. Traceability

| Defect | Criteria | Defect | Criteria |
|---|---|---|---|
| 1 | ID-04, M2-03 | A1 | ID-04, ID-07 |
| 2 | ID-03, ID-07 | A2 | M4-01, M6-01 |
| 3 | M2-05, M4-01 | A3 | M5-14 |
| 4 | M2-03, M4-07 | A4 | M2-05 |
| 5 | M3-03 to M3-07 | A5 | ID-01 |
| 6 | M2-12 | A6 | M2-10 |
| 7 | M1-02 | A7 | ID-09, M2-11, S3-03 |
| 8 | M3-01, M4-04 | A8 | M4-05, M4-09 |
| 9 | M5-14, M6-01, NFR-7 | A9 | M4-09 |
| 10 | M3-06, M5-13 | A10 | M5-13, M3-05 |
| 11 | S1-01 to S1-03, S2-01, S2-02, S3-01 | A11 | M3-01, M4-01, M4-10 |
| 12 | ID-09, S3-01, S3-03 | A12 | M3-08 |
| | | A13 | M6-02 |
| | | A14 | M5-10 |
| | | A15 | ID-07 |

Criteria IDs in this table omit the `AC-` prefix.

## 12. Out of scope

- Not yet raised with the user: multiple currencies or languages, seasonal pricing, coupons, changing booking dates, native mobile apps, housekeeping, channel managers.
- Partial refunds, per-hotel staff accounts, editing reviews.
- Remote deployment and hosting (OQ-8).
- Rewriting git history, and revoking the exposed mail credentials (owner actions).

## 13. Open questions

"Blocks release" means the release cannot be fully verified or safely published without it. No question blocks starting.

| ID | Question | Recommended default | Blocking |
|---|---|---|---|
| OQ-1 | Confirm the assumptions in section 2. | As stated | Non-blocking |
| OQ-2 | Have the old committed mail credentials been revoked? (They no longer work, per the user.) | Confirm revoked; history rewrite only with separate approval | Non-blocking |
| OQ-3 | When will Stripe test keys and mail keys be supplied? | Build without them; report section 10 items as not verified | Blocks release |
| OQ-4 | Confirm proposed numbers (lockout, password length, image size, review length, setup time, performance). | As proposed | Non-blocking |
| OQ-5 | Should `Developer` handle bookings and the other new admin features? | No (AS-10) | Non-blocking |
| OQ-6 | Limit simultaneous holds per guest? | No limit | Non-blocking |
| OQ-7 | Closed: confirmation email belongs to the provider. | - | - |
| OQ-8 | Is remote deployment wanted, and where? | Local Docker only | Non-blocking |
| OQ-9 | Are housekeeping and channel managers, also previously excluded, wanted? | Keep excluded | Non-blocking |
| OQ-10 | CI cannot reach the local shared services. May it start a temporary database and identity stand-in for tests? | Yes, inside the CI run only | Non-blocking |
| OQ-11 | Until mail works, existing users cannot verify email and so cannot link. May the owner mark them verified in Keycloak? | Yes, case by case | Non-blocking |
