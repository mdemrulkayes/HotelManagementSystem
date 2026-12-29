# Architecture: Hotel Reservation System modernization

Date: 2026-12-22, amended 2026-12-23 (use-case structure, D15; facts from slice 1). Implements [requirements.md](requirements.md) and supplies the data listed in [ux.md](ux.md). Slices 2 to 6 have not been built or run. "Slice" always means a delivery slice; one operation in code is a "use case". Items marked **[verify]** are assumptions about library or platform behaviour that the owner must prove in the named slice before relying on them. The `AC-` prefix is omitted from criteria IDs.

## 1. Context and overview

### 1.1 Constraints

- .NET 11 (SDK 11.0.101, packages 11.0.1), chosen by the user. Standard Term Support until 2028-11-14 ([policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)), the same date as .NET 10 LTS.
- Existing hosts stay: ASP.NET Core API, Blazor Server admin, Blazor WebAssembly guest. EF Core migrations and data are preserved. `.slnx` stays.
- SQL Server, Keycloak and Mailpit come from `D:\GitHubRepos\Infrastructure`, reached over the external network `infrastructure_default`.
- Runs locally in Docker only. No remote deployment.

### 1.2 Components

```mermaid
flowchart LR
  B([Browser])
  subgraph app[App repository, compose project hms]
    G[hms-guest<br/>nginx + Blazor WASM<br/>:5103]
    A[hms-admin<br/>Blazor Server<br/>:5102]
    P[hms-api<br/>ASP.NET Core API + workers<br/>:5101]
    S[hms-db-setup<br/>one-shot: migrate, upgrade, seed]
    V[(volume hms-images)]
  end
  subgraph infra[Shared Infrastructure repository]
    Q[(sql-server:1433)]
    K[keycloak:8080<br/>browser localhost:8180]
    M[mailpit:1025<br/>UI localhost:8025]
  end
  X[Stripe]
  B --> G
  B -->|bearer token| P
  B -->|cookie| A
  B -->|sign in| K
  B -->|hosted payment page| X
  A -->|Business services| Q
  P --> Q
  S --> Q
  A -->|write| V
  P -->|read, serves /images| V
  P -->|metadata, keys| K
  A -->|metadata, code and refresh| K
  P -->|sessions, refunds| X
  X -.->|signed webhook| P
  P -->|SMTP| M
```

It remains a modular monolith: one database, one business library, two server hosts. The admin site calls the business library directly. Only the API talks to Stripe and SMTP and runs background work, so secrets and workers exist in one place.

## 2. Solution and folder structure

| Project | Change | May reference |
|---|---|---|
| `Common` | Becomes the browser-safe contract library: DTOs, enums, `ErrorCodes`, shared validation constants. `KeyVault.cs`, `EmailSender.cs` and Mailjet are removed. No packages | nothing |
| `DataAccess` | Entities, `CoreDbContext`, migrations, `Setup/` (upgrade, seed) | Common |
| `Business` | Feature folders below, holding use cases (section 2.2). `Core/` and `Persistence/` (the old repositories) are deleted during slices 2 to 4 as their replacements are written; they are not converted | Common, DataAccess |
| `HotelManagementSystem.Api` | Controllers, `Infrastructure/` (auth, Stripe, SMTP, workers, errors) | Business, Common, DataAccess |
| `HotelManagementSystem.BlazorServer` | Admin UI, `Auth/` | Business, Common, DataAccess (DI registration only), Components |
| `HotelManagementSystem.BlazorWasm` | Guest UI, `Auth/`. The reference to `Business` is removed | **Common, Components only** |
| `HotelManagementSystem.Components` (new) | Razor class library: `tokens.css`, `base.css`, fonts, shared components from ux.md section 4 | Common |
| `tests/HotelManagementSystem.UnitTests` (new) | xUnit, bUnit and the architecture test | as needed |
| `tests/HotelManagementSystem.IntegrationTests` (new) | Real SQL Server and Keycloak through Testcontainers | Api, BlazorServer |
| `tests/HotelManagementSystem.EndToEndTests` (new) | Playwright and axe | none |

```
Common/Contracts/{Shared,Accounts,Catalog,Rooms,Bookings,Reviews,Dashboard}
Business/{Shared,Accounts,Catalog,Rooms,Images,Bookings,Payments,Reviews,Dashboard}
DataAccess/{Data,Configurations,Migrations,Setup}
HotelManagementSystem.Api/{Controllers,Infrastructure/{Auth,Errors,Email,Hosting,OpenApi,Shared,Payments,Workers}}
.github/{workflows/ci.yml,ci-infrastructure.yml}
infra/keycloak/hms-realm.json
scripts/{Set-KeycloakRealm.ps1,Test-EndToEnd.ps1}
config/{auth.env.example,admin.env.example}      config/*.env is git-ignored
start.ps1   .env.example   docker-compose.yml   Directory.Build.props   Directory.Packages.props   global.json
```

After slice 1, `Common/Contracts` holds `Accounts`, `Rooms`, `Bookings` and `Shared`; `Catalog` arrives in slice 3, `Reviews` and `Dashboard` in slice 6. `Infrastructure/Payments` and `Workers` arrive in slice 4.

Rules

- `Api/Infrastructure/Shared/*.cs` (database, health, logging, reference id) is compiled into **both** hosts as internal types, through a linked item in the admin project file. A change there changes the admin site too, so it may use only what both hosts reference.
- `Startup.cs` is folded into `Program.cs` in both hosts. The admin site moves to `AddRazorComponents().AddInteractiveServerComponents()` with global interactive server rendering, because the old `_Host.cshtml` stack depends on abandoned preview packages.
- Use cases and services take `IDbContextFactory<CoreDbContext>` and create one context per operation. A Blazor Server circuit outlives a request, so a scoped context is unsafe there.
- Each feature exposes `AddXxx(this IServiceCollection)`. Only the owner of `Program.cs` calls them.
- `docker-compose.dcproj` stays in the `.slnx`. If `dotnet build HotelManagementSystem.slnx` cannot load it, set `<Build Project="false" />` on that entry **[verify, slice 1]**.
- The user's only edit in `HotelManagementSystem.Api/appsettings.json` blanks a Stripe test key that is still in the last commit. Keep it blank. Connection strings in that file are empty and stay so; all secrets and connection strings come from `.env`. Do not restore the deleted `.sln`.
- Nullable reference types are enabled in every project. In `DataAccess`, legacy optional strings are declared `string?` so that enabling it causes no schema change.

### 2.1 Packages

Checked on nuget.org on 2026-12-22 unless noted. Central versions in `Directory.Packages.props`.

| Package | Version | Licence | Use |
|---|---|---|---|
| Microsoft.EntityFrameworkCore.SqlServer, .Design; Microsoft.AspNetCore.Identity.EntityFrameworkCore | 11.0.1 | MIT | Data. Identity package is kept for the existing table mapping only |
| Microsoft.AspNetCore.Authentication.JwtBearer, .OpenIdConnect | 11.0.1 | MIT | API, admin sign-in |
| Microsoft.AspNetCore.Components.WebAssembly, .DevServer, .Authentication | 11.0.1 | MIT | Guest site |
| Microsoft.AspNetCore.OpenApi | 11.0.1 | MIT | OpenAPI document |
| Swashbuckle.AspNetCore.SwaggerUI | 11.0.1 | MIT | API reference page only |
| Stripe.net | 53.3.0 | Apache-2.0 | Payments, refunds |
| MailKit | 5.2.0 | MIT | SMTP |
| xunit.v3 | 4.0.4 | Apache-2.0 | Tests and assertions |
| bunit | 2.15.2 | MIT | Component tests |
| Testcontainers.MsSql, .Keycloak | 4.17.0 | MIT | Integration tests |
| Microsoft.Playwright | 1.66.1 | MIT | End to end |
| Deque.AxeCore.Playwright | 4.14.0 | MIT (dependency MPL-2.0) | Accessibility |
| TngTech.ArchUnitNET (added in slice 2, checked 2026-12-23) | 0.13.5 | Apache-2.0 | Architecture test, unit test project only |

- ArchUnitNET must be shown to read .NET 11 assemblies **[verify, slice 2]**. If it cannot, a test that scans the `Business` source files for the same rules replaces it. Use the base package, not its xUnit extension. It brings Newtonsoft.Json into the unit test project only.
- Removed from the apps: AutoMapper, Mailjet.Api, Newtonsoft.Json, Blazored.LocalStorage, Application Insights, Serilog and its SQL sink, the 3.x preview, rc and alpha Blazor packages, Microsoft.AspNetCore.Identity 2.2, System.Net.Http.Json. Built-in JSON console logging replaces Serilog.
- Rejected: FluentAssertions (version 8 needs a paid licence for commercial use) in favour of xUnit assertions; a mocking library in favour of small hand-written fakes; a mediator library, because plain classes are enough (D15); ImageSharp (licence terms vary by use) because no image processing is required.
- xUnit v3 4.x runs on Microsoft.Testing.Platform. `global.json` pins SDK 11.0.101 (`rollForward: latestPatch`) and sets `"test": { "runner": "Microsoft.Testing.Platform" }` ([docs](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-test-mtp)).
- `Directory.Build.props`: `net11.0`, nullable, `NuGetAudit` with mode `all` and level `high`, `NU1903;NU1904` as errors. This is the package gate for M1-02 and CI-02.

### 2.2 Use cases in `Business`

Applies to all new code from slice 2. The reasons and the options compared are in [architecture-style-options.md](architecture-style-options.md).

```
Business/
  Shared/      Actor, AppException, RoomLock, HotelClock, BookingRules; Emails/ (outbox row and email texts, used by Bookings and Payments)
  Accounts/    AccountService (IAccountService)
  Catalog/     GetSearchOptions (E4); HotelAdminService; CatalogAdminService
  Rooms/       SearchRooms (E5); GetRoom (E6); RoomAdminService
  Images/      ImageStore (IImageStore)
  Bookings/    GetQuote (E7); CreateBooking (E9) with its helper CheckoutSession (outcome table of 6.3);
               ListMyBookings (E10); GetMyBooking (result of E14); GetBooking (E11, and the result of E12 and E13);
               CancelBooking (E14 and admin); CheckInBooking; CheckOutBooking; RetryRefund; BookingAdminService
  Payments/    IPaymentGateway; ProcessSession; CheckPayment (E12); AbandonCheckout (E13); SettleHold; ProcessRefund
  Reviews/     ListRoomReviews (E8); AddReview (E15); ReviewAdminService
  Dashboard/   DashboardService
HotelManagementSystem.Api/Controllers/   thin; PaymentsController holds E12, E13 and E16
```

One type per file; each feature also has its `AddXxx()` file.

```csharp
public sealed class CreateBooking(IDbContextFactory<CoreDbContext> db, RoomLock rooms, CheckoutSession sessions)
{
    public Task<CheckoutResult> HandleAsync(Actor actor, CheckoutRequest request, CancellationToken ct);
}
```

**Style**

- Each guest operation, and each action that changes a booking or payment, is one plain class in its own file with one public `HandleAsync`. It has no interface, base class or marker type, and no mediator is used.
- Admin screens that only list and edit data keep one service per feature. The admin interfaces of section 5.5 stay as they are: admin pages are built and tested against them. `BookingAdminService` lists and reads, and passes its four actions to the use cases.
- A use case called for a person takes the `Actor` and checks the role and ownership itself. Validation is in the use case; mapping is an EF Core projection beside the query. System use cases (`ProcessSession`, `SettleHold`, `ProcessRefund`) take no `Actor` and are called only by the webhook, the workers and other `Payments` code.
- **`CancelBooking` is told which rule applies**, owner or admin, by its caller. It never infers this from the roles, so a person who is both `User` and `Admin` cannot skip the ownership and window checks through E14.
- E12, E13 and E14 run the action, then the read use case for the response.
- Controllers stay and inject use cases as action parameters. They map HTTP to a use case and contain no rules.
- Tests stay in the test projects, in folders that match the features.

**Dependencies**

| Code | May use |
|---|---|
| Any feature | `Business/Shared`, `Common`, `DataAccess`. It may read any table by projection |
| `Bookings` | also `Payments`, only `IPaymentGateway` and its result types; and `Images`, only `IImageStore` |
| `Rooms` | also `Images`, only `IImageStore` |
| Any other pair of features | Nothing from each other. `Payments` never uses `Bookings` |
| Hosts | Use cases, section 5.5 interfaces, `AddXxx()`. Workers open a service scope per batch and hold no booking rules. The email worker handles the `EmailMessages` table itself, because `IEmailSender` is in the API project |

- `Shared` accepts only rules needed by two or more features.
- Availability, price, permitted actions and every change of booking status or refund state, including the first one, exist only in `BookingRules`. It checks the change and adds the `BookingStatusChanges` row.

**Enforcement.** Project references keep the browser out of `Business`, and Stripe out of `Business`. `UnitTests/Architecture` checks the table above, that only `BookingRules` sets a booking's status or refund state, and that only `RoomLock` begins a transaction in `Business`. The feature table is checked from slice 2; the `RoomLock` and `BookingRules` checks are added with those classes in slices 3 and 4. Exempt: `DataAccess/Setup`, and `Business/Core` and `Business/Persistence` until they are deleted.

## 3. Data model

### 3.1 Entities

```mermaid
erDiagram
  Hotels ||--o{ HotelRooms : has
  RoomTypes ||--o{ HotelRooms : classifies
  HotelRooms ||--o{ HotelRoomImages : shows
  HotelRooms ||--o{ RoomAmenities : has
  Amenities ||--o{ RoomAmenities : used
  HotelRooms ||--o{ Bookings : booked
  Users |o--o{ Bookings : makes
  Users ||--o{ AspNetUserLogins : "linked to"
  Bookings ||--o{ BookingStatusChanges : history
  Bookings ||--o{ EmailMessages : notifies
  Bookings ||--o| Reviews : "reviewed by"
```

Conventions: money `decimal(18,2)`; stay dates `date` (`DateOnly`); instants `datetime2` in UTC with suffix `Utc`; enums `tinyint`; every listed foreign key is `Restrict` unless noted. `NormalizedName` is the trimmed, upper-cased name set by the service.

**Users** (existing, `ApplicationUser : IdentityUser`): keeps `Id, UserName, Email, NormalizedEmail, EmailConfirmed, PhoneNumber, Name, IsDeleted, UserType, FbUserId`. Slice 2 drops `PasswordHash` and `RefreshToken` (`Ignore` in the model). `EmailConfirmed` on an account created by this version means "the provider reported it verified". New accounts have `UserName = "{provider}|{subject}"`.

**AspNetUserLogins** (existing): the identity link. `LoginProvider` = provider key, `ProviderKey` = subject; primary key on both. A provider key is permanent and must never be reused for another issuer.

`Role`, `AspNetUserRoles`, `AspNetUserClaims`, `AspNetRoleClaims`, `AspNetUserTokens` stay untouched and unread, except by the upgrade report. No `UserManager`, `SignInManager` or `AddIdentity` remains after slice 2.

**Hotels** (new)

| Column | Type | Rule |
|---|---|---|
| Id | int identity | PK |
| Name, NormalizedName | nvarchar(200) | required; unique on NormalizedName |
| Address | nvarchar(500) | required |
| TimeZoneId | nvarchar(100) | required, IANA id |
| TaxPercent | decimal(5,2) | check 0 to 100 |
| CancellationWindowDays | int | check 0 to 365, default 2 |
| IsActive | bit | default 1 |
| RowVersion | rowversion | |

**RoomTypes**, **Amenities** (new): `Id`, `Name` nvarchar(100), `NormalizedName` nvarchar(100) unique. **RoomAmenities**: PK `(RoomId, AmenityId)`, cascade from the room, restrict from the amenity.

**HotelRooms** (existing) adds `HotelId` FK, `RoomTypeId` FK, `NormalizedName` nvarchar(230), `RowVersion`. Drops `IsBooked` (slice 4). Unique filtered index `(HotelId, NormalizedName) WHERE IsDeleted = 0`. `Name` and `Details` stay `nvarchar(max)` in the table so that no legacy value is truncated; the service limits new names to 200 and details to 4000. Rate, size and occupancy above 0 are service rules, not constraints, because legacy rows may break them.

**HotelRoomImages** (existing): `RoomImageUrl` is renamed `LegacyUrl` nvarchar(max) null and no longer used. Adds `FileName` nvarchar(260) null (the part after the last `/` or `\`) and `SortOrder` int. `FileName` is null only for legacy rows whose URL was null, empty or too long; they show the fallback. New rows always have it. Cascade from room.

**Bookings** (existing table `RoomOrderDetails`, renamed with `RenameTable`; entity `Booking`)

| Column | Type | Notes |
|---|---|---|
| Id | int identity | Reference shown to people is `HB-{Id:D6}`, computed, not stored |
| UserId | nvarchar(450) null | FK Users. Null when a legacy value matches no user |
| LegacyUserId | nvarchar(max) null | Original value when it did not match |
| RoomId | int | FK, changed from cascade to restrict |
| GuestName, GuestEmail | nvarchar(max), email null | From the account, renamed from Name, Email |
| CheckIn, CheckOut | date | Converted from datetime2. Old values were UTC instants, so dropping the time keeps the UTC date; rows not at midnight are reported |
| Guests | int null | Null on legacy rows |
| NightlyRate | decimal null | Null on legacy rows |
| TaxPercent | decimal(5,2) | Legacy 0 |
| Subtotal, Tax, Total | decimal | Legacy: `Total = Subtotal = TotalCost`, Tax 0 |
| CancellationWindowDays | int | Legacy 2 |
| Status | tinyint | 0 Unmapped (setup only), 1 Pending, 2 Confirmed, 3 CheckedIn, 4 CheckedOut, 5 Cancelled, 6 Expired |
| HoldExpiresUtc | datetime2 null | |
| StripeSessionId | nvarchar(255) null | Indexed. Not unique: legacy values may repeat |
| CheckoutUrl | nvarchar(max) null | To resume payment; cleared when settled |
| PaymentIntentId | nvarchar(255) null | |
| PaymentReceivedUtc | datetime2 null | Set only after verification with Stripe |
| PaymentSettledUtc | datetime2 null | The session can no longer change (paid, or expired at Stripe). Set on every legacy row by the migration, so workers never poll old sessions |
| RefundState | tinyint | 0 None, 1 Pending, 2 Refunded, 3 Failed |
| RefundFailureReason | nvarchar(500) null | |
| RefundId | nvarchar(255) null | |
| RefundAttempt | int | default 0; part of the idempotency key |
| RefundTries | int | default 0; automatic tries within the attempt |
| RefundNextTryUtc | datetime2 null | |
| NeedsReview, ReviewNote | bit, nvarchar(500) null | DM-4 |
| LegacyIsPaid | bit null | Renamed from IsPaymentSuccessful; null on new rows; grants nothing |
| CreatedUtc | datetime2 null | Null on legacy rows |
| RowVersion | rowversion | |

- Checks: `CheckOut > CheckIn OR LegacyIsPaid IS NOT NULL`; `Status BETWEEN 0 AND 6`; `RefundState BETWEEN 0 AND 3`; `Guests IS NULL OR Guests > 0`; `TaxPercent BETWEEN 0 AND 100`; `Total = Subtotal + Tax`; `(Subtotal >= 0 AND Tax >= 0 AND (NightlyRate IS NULL OR NightlyRate >= 0)) OR LegacyIsPaid IS NOT NULL`. The legacy exemption is needed because the old browser supplied the amount; a negative legacy total is kept and marked for review.
- Indexes: `(RoomId, CheckIn, CheckOut) INCLUDE (Status, HoldExpiresUtc)`; `(UserId, Id DESC)`; `(Status, HoldExpiresUtc)`; `(HoldExpiresUtc) WHERE PaymentSettledUtc IS NULL`; `(RefundState, RefundNextTryUtc) WHERE RefundState = 1`; `(StripeSessionId)`; unique `(PaymentIntentId)` and unique `(RefundId)`, each `WHERE ... IS NOT NULL`.
- **"Paid"** for cancelling and refunding means `PaymentReceivedUtc IS NOT NULL OR LegacyIsPaid = 1` (`BookingRules.IsPaid`). `LegacyIsPaid` never confirms a booking and never makes `paymentReceived` true in the contract.

**BookingStatusChanges**: `Id` bigint, `BookingId`, `Status` tinyint null, `RefundState` tinyint null, `AtUtc`, `ActorUserId` null, `ActorName` nvarchar(256) ("System" for workers). Written in the same `SaveChanges` as the change.

**EmailMessages**: `Id`, `BookingId`, `Kind` (1 Confirmation, 2 Cancellation), `Status` (1 Pending, 2 Sending, 3 Sent, 4 Failed, 5 Off), `Tries`, `NextTryUtc`, `LastError` nvarchar(500), `CreatedUtc`, `SentUtc`. Unique `(BookingId, Kind)`; index `(Status, NextTryUtc)`.

**Reviews**: `Id`, `BookingId` unique, `RoomId`, `Stars` check 1 to 5, `Text` nvarchar(1000), `FirstName` nvarchar(100), `CreatedUtc`, `IsHidden`, `HiddenByUserId`. Index `(RoomId, IsHidden, CreatedUtc)`.

**UpgradeRuns**: `Step` nvarchar(100) PK, `CompletedUtc`, `Report` nvarchar(max).

### 3.2 Migrations

| Slice | Migration | Content |
|---|---|---|
| 1 | `Net11Baseline` | Model snapshot refresh and `UpgradeRuns`. Must contain no other operation; any extra one is a defect to explain first |
| 2 | `ProviderIdentity` | Drop password and refresh token columns |
| 3 | `Catalogue` | Hotels, types, amenities, room and image columns, with the backfill below |
| 4 | `Bookings` | Rename and convert the order table with all columns of 3.1, including refund columns; status changes; drop `IsBooked` |
| 5 | `Emails` | `EmailMessages` |
| 6 | `Reviews` | `Reviews` |

Generated by `database-engineer`, reviewed as SQL, never edited after merge.

Rules for `Bookings`:

- **User key.** The old `UserId` came from the browser, so it may match no user. In migration SQL, in this order: make `UserId` nullable; add `LegacyUserId`; copy unmatched values into it and set their `UserId` to null; alter `UserId` to `nvarchar(450) NULL`; add the index and the foreign key. This cannot wait for the C# step.
- **Generated renames are checked by hand.** `TotalCost` must become `RenameColumn` to `Total` and then a type change, never drop and add. The same applies to `Name`, `Email`, `CheckInDate`, `CheckOutDate`, `IsPaymentSuccessful`, and to the renamed primary key, foreign key and index.
- The migration sets `PaymentSettledUtc`, `Subtotal = Total`, `Tax = 0` and status 0 (Unmapped) on existing rows before adding the checks.
- `Down` methods are not a rollback plan. Rollback means restoring the backup.

### 3.3 When setup runs

`hms-db-setup` uses the API image with the argument `--setup` and exits. It is the only thing that changes the schema; apps never migrate. `start.ps1` runs it before starting the apps.

1. Wait up to 90 s for SQL Server.
2. If the database already holds users or rooms and migrations are pending, require `Upgrade__BackupConfirmed=true` (`start.ps1 -BackupConfirmed`); otherwise stop and print the documented backup command.
3. Apply migrations (EF Core takes its own migration lock).
4. Run each missing upgrade step in its own transaction, recording it in `UpgradeRuns`:

| Step | Slice | Work |
|---|---|---|
| `identity` | 2 | Report accounts holding legacy Admin or Developer roles (DM-5) |
| `catalogue` | 3 | Give the default hotel its configured name and time zone (`Upgrade__DefaultHotelName`, `Upgrade__DefaultHotelTimeZone`) |
| `bookings` | 4 | Map statuses, find conflicts, write the report lists of 3.4 |
| `demo-seed` | 3 | Hotels, rooms, types, amenities, images. Only when `Seed__Demo=true` and no hotel exists; recorded only when it really ran |
| `demo-reviews` | 6 | Completed demo bookings (no account) with reviews. Only when `Seed__Demo=true` and `demo-seed` is recorded |

A completed step never runs again, so later additions always get a new step name.

5. Write the combined report to `/data/reports/upgrade-report.md` (volume `hms-reports`); `start.ps1` prints its location. It contains email addresses, so it is never logged.

A failure names the step and exits non-zero, and the apps are not started. Finished steps are skipped on the next run (DM-6).

### 3.4 Mapping rules

- **Rooms (DM-8).** If any room exists, the `Catalogue` migration inserts one hotel (placeholder zone `Etc/UTC`, tax 0, window 2) and the type "Standard", assigns every room, including deleted ones, then makes the columns required. `NormalizedName` is `LEFT(UPPER(TRIM(Name)), 200)`. When live rooms then share a value, the later ones get the suffix `#{Id}`. The displayed name never changes; the report lists shortened and suffixed names.
- **Orders (DM-2, DM-3).** Paid with check-out on or before the hotel's today becomes CheckedOut; other paid becomes Confirmed; unpaid becomes Expired. This runs in C# because "today" needs the hotel's zone.
- **Conflicts (DM-4).** `NeedsReview` with a note for every migrated Confirmed booking that overlaps another, and for every row whose check-out is not after check-in. Nothing else is changed.
- **Report lists for orders:** unmatched users; unpaid orders that have a Stripe session, for a manual check in the Stripe console, because the workers do not poll them; negative totals; dates that were not at midnight UTC; sessions used by more than one order.
- **Facebook (DM-7).** `FbUserId` is kept as data and never read.
- **Images.** The old files live in `HotelManagementSystem.BlazorServer/wwwroot/RoomImages` on the machine that ran the old version. `start.ps1 -ImportImages <folder>` copies them into the volume. A missing file, or a null or over-long URL, shows the fallback and is listed in the report.

### 3.5 Demo seed

Two hotels in different time zones with different tax, three or more rooms with types, amenities and images (simple illustrations made for this repository, embedded in `DataAccess`). Demo people are created in Keycloak by the realm script, not in the database.

## 4. Identity

### 4.1 Flows

| Client | Flow | Session |
|---|---|---|
| Guest WASM | Authorization code + PKCE, public client, `Microsoft.AspNetCore.Components.WebAssembly.Authentication` | Tokens in the tab's `sessionStorage`; access token lifetime 5 minutes |
| Admin Blazor Server | Authorization code + PKCE, confidential client, cookie | HttpOnly cookie holding only a key; tokens in a server-side `ITicketStore` (memory) |
| API | JWT bearer | None |

A new browser tab on the guest site needs one click on "Sign in", which is silent when the provider session is alive. An admin container restart also signs people in again silently.

**PKCE in the browser, not a BFF.** A backend-for-frontend keeps tokens out of the browser, but needs a server session store, cross-site request protection, cookie renewal and a proxy in front of a site that is otherwise static files. The API must accept bearer tokens in any case (ID-03, M5-16). Accepted risk: script injection could steal a 5-minute token. Mitigations: no third-party scripts, strict Content-Security-Policy (section 9.3), Razor output encoding, short lifetime.

### 4.2 What "any provider" really means

An API can validate an access token only if it is a signed JWT whose issuer and audience it knows. That gives two honest classes:

| Class | Examples | How to add |
|---|---|---|
| Direct | Keycloak, Microsoft Entra ID, Auth0, Okta with a custom authorization server | A configuration entry. The provider must allow a public PKCE client, issue JWT access tokens for this API's audience, and put `email`, `email_verified` and a role claim in the access token |
| Brokered | Google, GitHub, Facebook, SAML providers: opaque API tokens, no public client without a secret, or no OpenID Connect | Add it in Keycloak under Identity providers. The app sees only Keycloak. No app change |

**Recommendation:** the app validates a configured list of issuers directly, which ID-02 requires (Keycloak's own entry must be removable). For everyday additions, especially social sign-in, broker through Keycloak: it works for every provider and keeps roles in one place. "Trust email" must stay off for brokered providers that do not verify email.

### 4.3 Provider configuration

`config/auth.env`, given to both `hms-api` and `hms-admin`. The key (`keycloak`) is the permanent provider key.

```
Authentication__Providers__keycloak__DisplayName=Keycloak
Authentication__Providers__keycloak__Authority=http://localhost:8180/realms/hms
Authentication__Providers__keycloak__MetadataAddress=http://keycloak:8080/realms/hms/.well-known/openid-configuration
Authentication__Providers__keycloak__Audience=hms-api
Authentication__Providers__keycloak__GuestClientId=hms-guest
Authentication__Providers__keycloak__AdminClientId=hms-admin
Authentication__Providers__keycloak__Scopes=openid profile email
Authentication__Providers__keycloak__RoleClaim=roles
Authentication__Providers__keycloak__AccountUrl=http://localhost:8180/realms/hms/account
Authentication__Providers__keycloak__SupportsRegistration=true
```

| Setting | Required | Default |
|---|---|---|
| DisplayName, Authority, Audience, GuestClientId, AdminClientId, RoleClaim | yes | |
| MetadataAddress | no | `{Authority}/.well-known/openid-configuration` |
| Scopes | no | `openid profile email` |
| AdminScopes | no | the value of Scopes; direct providers need `offline_access` here |
| EmailClaim, EmailVerifiedClaim, NameClaim | no | `email`, `email_verified`, `name` |
| RoleMappings__{providerValue} | no | identity mapping for `Admin`, `Developer`, `User` |
| AccountUrl, SupportsRegistration | no | none, `false` |
| AdminClientSecret | yes, admin only | From `.env` or `config/admin.env`; the API never receives it |

- **Browser and container addresses.** `Authority` is the public issuer and is what the browser and `ValidIssuer` use. `MetadataAddress` is the internal address. Keycloak then returns internal token and key endpoints while the issuer and the authorization page stay `localhost:8180`.
- **HTTP metadata** is allowed only when the environment is Development. Elsewhere an `http` address stops startup with a message naming the setting.
- A missing or empty provider list stops startup of API and admin (M6-03).
- The guest site holds no provider settings. It reads `GET /api/config`.
- Adding a provider also needs its origin in `GUEST_CSP_ORIGINS`.

### 4.4 API validation

- One `JwtBearer` scheme per provider, plus a policy scheme that reads the unverified `iss` only to choose the scheme. Unknown or missing issuer goes to a scheme that always refuses.
- Validate signature, issuer, audience, lifetime (30 s skew). `MapInboundClaims = false`. An ID token fails because its audience is the client.
- After validation `IAccountService.ResolveAsync` finds the link by provider and subject and adds claims `hms:uid`, `hms:link` and mapped roles. No recognised role means `User`.

| Policy | Rule |
|---|---|
| `SignedIn` | Valid token |
| `Guest` | `hms:uid` present and role `User` or `Developer` |

The fallback policy is `SignedIn`; public endpoints are marked explicitly.

### 4.5 Account linking

On a sign-in whose `(provider, subject)` is unknown, using only claims from the validated token:

1. Candidates are accounts with the same normalised email that are legacy (no login rows) or have `EmailConfirmed = 1`. An account created by an unverified sign-in is never a candidate, so nobody can prepare an account to capture a later owner.
2. No candidate: create an account.
3. One candidate and `email_verified` is not true: link nothing, create nothing, `emailUnverified`.
4. One candidate, verified, already linked to another subject **of the same provider**: `linkedElsewhere`.
5. Several candidates, or a deleted one: `linkedElsewhere`.
6. Otherwise add the login row, refresh name and email, log the link.

A blocked person may browse only; every `Guest` endpoint returns 403 `account_not_linked`. The rule is evaluated again on each request, so verifying the email later fixes it without support work. Parallel first requests are settled by the primary key on the login row. Name and email are refreshed from the token when they change.

Requirement AS-12 and OQ-11 remain true: with verification off, the owner marks a person verified in Keycloak. Test that changing the email in Keycloak while verification is off does not leave the new address marked verified **[verify, slice 2]**; if it does, disable email editing in the realm profile.

### 4.6 Renewal and sign-out

- **Guest.** The library renews when a token is requested. It should use the refresh token returned by Keycloak, falling back to a hidden frame **[verify, slice 2]**. Failure raises `AccessTokenNotAvailableException`, shown as the session-ended banner. Keycloak refresh token rotation stays off, because several tabs share one client session.
- **Admin.** A revalidating authentication state provider checks every minute. When the access token is near expiry it refreshes through one lock per session and updates the ticket store and roles. If the refresh is refused, the ticket is removed, the circuit loses its identity and the page shows the session-ended message. The cookie handler uses the same refresher.
- A revoked or disabled person therefore loses access within about 5 minutes (S3-04, ID-04).
- **Sign-out** ends the app session and calls the provider's end-session endpoint on both sites. The admin sign-out is a POST with an antiforgery token.
- Admin OpenID Connect uses `response_mode=query` and `SameSite=Lax` correlation cookies, because form posts need secure cookies and local development is HTTP. The cookie is named `hms-admin`; browsers share localhost cookies across ports.
- Return addresses must be local paths; anything else becomes the home page.

### 4.7 Several providers in the guest site

The library supports one provider per load. The chooser stores the key in `sessionStorage` and does a full page load; `Program.cs` reads it before building the host. One provider means no chooser. Register adds `prompt=create` (Keycloak 26.1 and later) when `SupportsRegistration` is true; otherwise Register is hidden.

**ID-01 and the admin site.** The admin site offers Sign in only. This satisfies ID-01 if it is read as "when either offered action is chosen", since a person can still register from the provider's page and gets only `User`. The literal wording expects Register on both sites, so the criterion should be amended to "Sign in on either site, or Register on the guest site".

### 4.8 Keycloak realm

- **Owner: this repository**, `infra/keycloak/hms-realm.json`. It changes with the app's code, and the app must not depend on a file in another repository. This replaces the import described in requirements section 10. Nothing is written to the Infrastructure repository.
- **Applied by** `scripts/Set-KeycloakRealm.ps1` through the Keycloak admin REST API, because the startup import skips existing realms. It creates the realm if absent, otherwise updates realm settings, roles, clients and mappers by name. It never deletes and touches only `hms`. Demo users are created if absent; an existing user's password is never changed.
- It needs the Keycloak admin sign-in, taken from `KEYCLOAK_ADMIN_USERNAME` and `KEYCLOAK_ADMIN_PASSWORD` in `.env`, or prompted.

| Item | Value |
|---|---|
| Roles | `Admin`, `Developer`, `User`. None is a default role |
| Client `hms-guest` | Public, code flow, PKCE S256 required, no direct grants. Redirects `http://localhost:5103/authentication/*` and `http://localhost:5101/swagger/oauth2-redirect.html`; web origins of both |
| Client `hms-admin` | Confidential, code flow, PKCE. Redirects `http://localhost:5102/signin-oidc/*`, sign-out `http://localhost:5102/signout-callback/*` |
| Mappers | Realm roles to flat claim `roles` in ID and access tokens; audience `hms-api` on `hms-guest` |
| Self-registration | On |
| Password policy | 8 characters, 1 upper, 1 lower, 1 digit, 1 symbol |
| Lockout | 5 failures, 15 minutes, temporary |
| Lifetimes | Access 5 min, session idle 30 min, maximum 10 h |
| SMTP | `mailpit:1025`, no authentication or TLS |
| Demo users | One Admin and one User, emails marked verified. Passwords generated into `.env` |
| Google sign-in (AC-ID-10) | Identity provider `google`, Keycloak's built-in type, scopes `openid profile email`, default first-login flow (an existing account must be proven before linking; never automatic linking). Trust email on, because Google reports verified addresses; confirm in Keycloak's documentation that an unverified Google address is not marked verified **[verify, slice 2]**. Created or updated by the realm script only when both `GOOGLE_CLIENT_ID` and `GOOGLE_CLIENT_SECRET` are set in `.env`; otherwise disabled if present. The app code does not change. Redirect address to register at Google: `http://localhost:8180/realms/hms/broker/google/endpoint` |

- **One mail switch.** `KEYCLOAK_SMTP_HOST` set (default `mailpit`): SMTP, email verification and password reset are on. Empty: all three are off, so no screen promises an email (ID-09, AS-16). Mailpit counts as configured mail locally, which makes account linking self-service in the demo.
- The admin client secret is generated into `.env` by `start.ps1` and set on the client by the script. The committed file contains no secret.

## 5. API contract

### 5.1 Conventions

- Base address `http://localhost:5101`. JSON, camelCase, enums as camelCase strings, `DateOnly` as `yyyy-MM-dd`, instants as ISO 8601 UTC with `Z`, money as JSON numbers with at most 2 decimals. Unknown request properties are ignored (M2-05).
- C# records below live in `Common/Contracts` and are the source of truth. A type without `?` is never null.
- The API serves the guest site only. Admin operations have no HTTP endpoint (section 5.5).
- `X-Reference-Id` is on every response and equals `referenceId` in errors.

```csharp
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

// application/problem+json for every 4xx and 5xx
public sealed record ApiError(
    string Type, string Title, int Status, string? Detail,
    string Code,                                       // ErrorCodes
    string ReferenceId,
    IReadOnlyDictionary<string, string[]>? Errors,     // camelCase field -> messages, only for validation_failed
    int? BookingId,                                    // only for own_hold_exists
    BookingStatus? CurrentStatus);                     // only for status_changed, not_allowed
```

| Code | Status | Meaning |
|---|---|---|
| `validation_failed` | 400 | See `errors` |
| `invalid_signature` | 400 | Webhook only |
| `unauthenticated` | 401 | Missing or invalid token |
| `forbidden` | 403 | Role not allowed |
| `account_not_linked` | 403 | See `GET /api/me` |
| `not_found` | 404 | Missing, not offerable, or not yours |
| `room_unavailable` | 409 | Dates taken |
| `own_hold_exists` | 409 | Taken by the caller's own live hold for other dates; `bookingId` given |
| `status_changed` | 409 | Lost a concurrent change |
| `not_allowed` | 409 | Rule refuses it; `detail` has the reason |
| `already_reviewed` | 409 | |
| `payment_unavailable` | 503 | Stripe unreachable or not configured |
| `server_error` | 500 | Generic text only |

Every endpoint can return 500. Endpoints with policy `SignedIn` or `Guest` can return 401; `Guest` can also return 403 with either code. These are not repeated below.

### 5.2 Endpoints

| # | Method and route | Policy | Request | Success | Other statuses | Slice |
|---|---|---|---|---|---|---|
| E1 | GET `/api/config` | public | | 200 `PublicConfig` | | 2 |
| E2 | GET `/api/me` | SignedIn | | 200 `Me` | | 2 |
| E3 | PUT `/api/me/phone` | SignedIn, linked | `UpdatePhoneRequest` | 200 `Me` | 400, 403 `account_not_linked` | 2 |
| E4 | GET `/api/search-options` | public | | 200 `SearchOptions` | | 3 |
| E5 | GET `/api/rooms` | public | query `RoomSearch` | 200 `RoomSearchResult` | 400 | 3, dates 4 |
| E6 | GET `/api/rooms/{id}` | Guest | | 200 `RoomDetails` | 404 | 3 |
| E7 | GET `/api/rooms/{id}/quote` | Guest | query `StayQuery` | 200 `Quote` | 400, 404 | 4 |
| E8 | GET `/api/rooms/{id}/reviews` | public | query `page` | 200 `RoomReviews` | 404 | 6 |
| E9 | POST `/api/bookings` | Guest | `CheckoutRequest` | 201 `CheckoutResult` (200 when resumed) | 400, 404, 409 `room_unavailable` or `own_hold_exists`, 503 | 4 |
| E10 | GET `/api/bookings` | Guest | query `page` | 200 `PagedResult<MyBooking>`, 20 a page | | 5 |
| E11 | GET `/api/bookings/{id}` | Guest, owner | | 200 `BookingResult` | 404 | 4 |
| E12 | POST `/api/bookings/{id}/check-payment` | Guest, owner | empty | 200 `BookingResult` | 404, 503 | 4 |
| E13 | POST `/api/bookings/{id}/abandon` | Guest, owner | empty | 200 `BookingResult` | 404 | 4 |
| E14 | POST `/api/bookings/{id}/cancel` | Guest, owner | empty | 200 `MyBooking` | 404, 409 | 5 |
| E15 | POST `/api/bookings/{id}/review` | Guest, owner | `ReviewRequest` | 201 `ReviewItem` | 400, 404, 409 `not_allowed` or `already_reviewed` | 6 |
| E16 | POST `/api/payments/stripe-webhook` | public, signed | raw body, `Stripe-Signature` | 200 empty | 400 `invalid_signature`, 503 no secret set | 4 |
| E17 | GET `/images/{fileName}` | public | | 200 image, immutable cache, `nosniff` | 404 | 3 |
| E18 | GET `/health/live`, `/health/ready` | public | | 200 text | 503 | 1 |
| E19 | GET `/openapi/v1.json`, `/swagger` | Development, or `OpenApi__Enabled=true` | | 200 | 404 otherwise | 1, sign-in 2 |

All pages start at 1. A page past the end returns empty `items`. A page below 1 returns 400.

### 5.3 Accounts, catalogue, rooms

```csharp
public sealed record PublicConfig(IReadOnlyList<AuthProviderInfo> Providers);
public sealed record AuthProviderInfo(string Key, string DisplayName, string Authority, string ClientId,
    IReadOnlyList<string> Scopes, bool SupportsRegistration);

public enum LinkStatus { Ok, EmailUnverified, LinkedElsewhere }
public sealed record Me(string? Name, string? Email, string? Phone, IReadOnlyList<string> Roles,
    LinkStatus LinkStatus, string ProviderKey, string ProviderName, string? AccountUrl);
public sealed record UpdatePhoneRequest(string? Phone);   // empty clears; else 5-32 of digits, spaces, + - ( ) .

public sealed record LookupItem(int Id, string Name);
public sealed record HotelOption(int Id, string Name, DateOnly HotelToday);
public sealed record SearchOptions(IReadOnlyList<HotelOption> Hotels, IReadOnlyList<LookupItem> RoomTypes,
    IReadOnlyList<LookupItem> Amenities);                 // active hotels only

// query: checkIn, checkOut, guests, hotelId, typeId, amenityIds (repeated), maxRate, page
public sealed record RoomSearch(DateOnly? CheckIn, DateOnly? CheckOut, int? Guests, int? HotelId, int? TypeId,
    int[]? AmenityIds, decimal? MaxRate, int Page = 1);
public sealed record RoomSearchResult(PagedResult<RoomSummary> Rooms, bool AnyRoomsExist);  // 50 a page
public sealed record RoomSummary(int RoomId, string Name, int HotelId, string HotelName, string TypeName,
    IReadOnlyList<string> Amenities, int Occupancy, string? ImageUrl, decimal NightlyRate, int Nights,
    decimal Subtotal, decimal TaxPercent, decimal Tax, decimal Total, string Currency,
    decimal? AverageRating, int ReviewCount);

public sealed record RoomDetails(int RoomId, string Name, int HotelId, string HotelName, string HotelAddress,
    DateOnly HotelToday, string TypeName, IReadOnlyList<string> Amenities, string Details, decimal SizeSqFt,
    int Occupancy, decimal NightlyRate, IReadOnlyList<string> ImageUrls, decimal? AverageRating, int ReviewCount);

public sealed record StayQuery(DateOnly? CheckIn, DateOnly? CheckOut, int? Guests);
public sealed record ActiveHold(int BookingId, DateTime HoldExpiresAt);
public sealed record Quote(int RoomId, DateOnly CheckIn, DateOnly CheckOut, int Guests, bool Available, int Nights,
    decimal NightlyRate, decimal Subtotal, decimal TaxPercent, decimal Tax, decimal Total, string Currency,
    int CancellationWindowDays, DateOnly CancelByDate, bool CanCancelOnline, ActiveHold? ActiveHold,
    DateOnly HotelToday);
```

Rules

- E5: dates and `guests` are required from slice 4. In slice 3 they are optional; without dates `nights` is 1. Without `hotelId`, hotels where check-in is already past are left out, and 400 on `checkIn` is returned only if it is past in every active hotel. `maxRate` must be above 0. Order: nightly rate, then name.
- E7: field errors are `checkIn`, `checkOut`, `guests`. `available` is true and `activeHold` is set when the caller holds exactly this room and these dates. `cancelByDate` is check-in minus the window; `canCancelOnline` is `hotelToday <= cancelByDate`.
- Room images come back as absolute URLs built from `Images__PublicBaseUrl`.
- Ratings are the average of visible reviews, one decimal, null when there are none.

### 5.4 Bookings, payments, reviews

```csharp
public enum BookingStatus { Pending, Confirmed, CheckedIn, CheckedOut, Cancelled, Expired }
public enum RefundState { None, Pending, Refunded, Failed }

public sealed record CheckoutRequest(int RoomId, DateOnly CheckIn, DateOnly CheckOut, int Guests);
public sealed record CheckoutResult(int BookingId, string Reference, string PaymentUrl, DateTime HoldExpiresAt, bool Resumed);

public sealed record BookingResult(int BookingId, string Reference, BookingStatus Status, RefundState RefundState,
    bool PaymentReceived, DateTime? HoldExpiresAt, string? PaymentUrl, int RoomId, string RoomName, string HotelName,
    DateOnly CheckIn, DateOnly CheckOut, int? Guests, int Nights, decimal? NightlyRate, decimal Subtotal,
    decimal TaxPercent, decimal Tax, decimal Total, string Currency, bool CanReview, int? ReviewStars);

public sealed record MyBooking(int BookingId, string Reference, int RoomId, string RoomName, string HotelName,
    string? ImageUrl, DateOnly CheckIn, DateOnly CheckOut, int? Guests, int Nights, decimal? NightlyRate,
    decimal Subtotal, decimal TaxPercent, decimal Tax, decimal Total, string Currency, BookingStatus Status,
    RefundState RefundState, bool PaymentReceived, DateTime? HoldExpiresAt, bool CanCancel, DateOnly CancelByDate,
    string? CancelBlockedReason, bool CanReview, string? ReviewBlockedReason, int? ReviewStars, DateTime? CreatedAt);

public sealed record ReviewRequest(int Stars, string Text);
public sealed record ReviewItem(int Id, string FirstName, int Stars, string Text, DateTime Date);
public sealed record RoomReviews(string RoomName, decimal? AverageRating, int ReviewCount, PagedResult<ReviewItem> Reviews); // 10 a page
```

- E11 to E14 return `paymentReceived = true` only after verification with Stripe. A Pending booking whose hold has lapsed is reported as `expired` even before the worker stores it.
- `paymentUrl` is present only while the caller's hold is live.
- E8 works for visitors. It returns 404 for a deleted or inactive room or hotel.
- E16 receives `checkout.session.completed`, `checkout.session.async_payment_succeeded`, `refund.updated`, `refund.failed`, `charge.refunded`. Other types return 200 and do nothing.

### 5.5 Admin service contract

The admin site calls these `Business` services in process. Every method takes an `Actor` and checks the role itself, so page rules are not the only barrier. Failures are `Business.Shared.AppException(code, message, innerException?)` with the codes of section 5.1. The message is shown to the user as it is; technical detail goes only in the inner exception.

Slice 1 built that class with `Code` and `Message` only. Task 2.1 adds the optional `Errors`, `BookingId` and `CurrentStatus` that `ApiError` (5.1) already defines, and 2.3 writes them in the API's exception handler. The contract does not change. `CurrentStatus` needs the new `BookingStatus` enum, so it is added in slice 4.

```csharp
public sealed record Actor(string UserId, string Name, IReadOnlySet<string> Roles);

public interface IHotelAdminService            // Admin; ListOptions also Developer
{
    Task<IReadOnlyList<LookupItem>> ListOptionsAsync(Actor a, CancellationToken ct);
    Task<IReadOnlyList<HotelRow>> ListAsync(Actor a, CancellationToken ct);
    Task<HotelRow> GetAsync(Actor a, int id, CancellationToken ct);
    Task<HotelRow> SaveAsync(Actor a, int? id, HotelInput input, string? version, CancellationToken ct);
    IReadOnlyList<TimeZoneOption> TimeZones();
}
public sealed record HotelRow(int Id, string Name, string Address, string TimeZone, decimal TaxPercent,
    int CancellationWindowDays, bool IsActive, int RoomCount, string Version);
public sealed record HotelInput(string Name, string Address, string TimeZone, decimal TaxPercent,
    int CancellationWindowDays, bool IsActive);
public sealed record TimeZoneOption(string Id, string Label);

public enum CatalogKind { RoomType, Amenity }
public interface ICatalogAdminService          // list: Admin, Developer; changes: Admin
{
    Task<IReadOnlyList<CatalogRow>> ListAsync(Actor a, CatalogKind kind, CancellationToken ct);
    Task<CatalogRow> SaveAsync(Actor a, CatalogKind kind, int? id, string name, CancellationToken ct);
    Task DeleteAsync(Actor a, CatalogKind kind, int id, CancellationToken ct);   // not_allowed when in use
}
public sealed record CatalogRow(int Id, string Name, int RoomCount);

public interface IRoomAdminService             // Admin, Developer
{
    Task<PagedResult<RoomRow>> ListAsync(Actor a, RoomListQuery q, CancellationToken ct);
    Task<RoomEdit> GetAsync(Actor a, int id, CancellationToken ct);
    Task<int> SaveAsync(Actor a, int? id, RoomInput input, string? version, CancellationToken ct);
    Task SetActiveAsync(Actor a, int id, bool active, string version, CancellationToken ct);
    Task DeleteAsync(Actor a, int id, string version, CancellationToken ct);
}
public enum RoomSort { Name, Hotel, Rate }
public sealed record RoomListQuery(int? HotelId, bool? IsActive, RoomSort Sort, bool Descending, int Page);  // 25 a page
public sealed record RoomRow(int Id, string? ImageUrl, string Name, int HotelId, string HotelName, string TypeName,
    IReadOnlyList<string> Amenities, int Occupancy, decimal NightlyRate, decimal SizeSqFt, bool IsActive,
    DateTime CreatedAt, string? CreatedBy, string Version);
public sealed record RoomEdit(int Id, int HotelId, string Name, int TypeId, IReadOnlyList<int> AmenityIds, int Occupancy,
    decimal NightlyRate, decimal SizeSqFt, string Details, IReadOnlyList<RoomImage> Images, bool HasBookings, string Version);
public sealed record RoomImage(string FileName, string Url);
public sealed record RoomInput(int HotelId, string Name, int TypeId, IReadOnlyList<int> AmenityIds, int Occupancy,
    decimal NightlyRate, decimal SizeSqFt, string Details, IReadOnlyList<string> ImageFileNames);   // final set, in order

public interface IImageStore                   // Admin, Developer
{
    Task<ImageUploadResult> SaveAsync(Actor a, string originalName, long size, Stream content, CancellationToken ct);
    Task DeleteUnusedAsync(TimeSpan olderThan, CancellationToken ct);
    string UrlFor(string fileName);
}
public enum ImageError { TooLarge, WrongType, NotAnImage }
public sealed record ImageUploadResult(RoomImage? Image, ImageError? Error);

public interface IBookingAdminService          // Admin
{
    Task<PagedResult<BookingRow>> ListAsync(Actor a, BookingListQuery q, CancellationToken ct);
    Task<BookingDetail> GetAsync(Actor a, int id, CancellationToken ct);
    Task<BookingDetail> CheckInAsync(Actor a, int id, string version, CancellationToken ct);
    Task<BookingDetail> CheckOutAsync(Actor a, int id, string version, CancellationToken ct);
    Task<BookingDetail> CancelAsync(Actor a, int id, string version, CancellationToken ct);
    Task<BookingDetail> RetryRefundAsync(Actor a, int id, string version, CancellationToken ct);
}
public enum EmailOutcome { NotDue, Pending, Sent, Failed, Off }
public sealed record BookingListQuery(int? HotelId, BookingStatus? Status, bool NeedsReviewOnly, bool EmailFailedOnly, int Page); // 25
public sealed record BookingRow(int Id, string Reference, string GuestName, string HotelName, string RoomName,
    DateOnly CheckIn, DateOnly CheckOut, decimal Subtotal, decimal Tax, decimal Total, BookingStatus Status,
    RefundState RefundState, bool NeedsReview, string? ReviewNote);
public sealed record ActionState(bool Allowed, string? BlockedReason);
public sealed record BookingEvent(BookingStatus? Status, RefundState? RefundState, DateTime At, string Actor);
public sealed record BookingDetail(BookingRow Booking, string? GuestEmail, string? GuestPhone, int? Guests,
    decimal? NightlyRate, decimal TaxPercent, int CancellationWindowDays, DateOnly HotelToday,
    string? RefundFailureReason, string? PaymentReference, string? RefundReference,
    EmailOutcome ConfirmationEmail, EmailOutcome CancellationEmail, IReadOnlyList<BookingEvent> History,
    ActionState CheckIn, ActionState CheckOut, ActionState Cancel, ActionState RetryRefund, string Version);

public interface IReviewAdminService           // Admin
{
    Task<PagedResult<ReviewRow>> ListAsync(Actor a, int? hotelId, bool? hidden, int page, CancellationToken ct);  // 25
    Task SetHiddenAsync(Actor a, int id, bool hidden, CancellationToken ct);
}
public sealed record ReviewRow(int Id, DateTime Date, string HotelName, string RoomName, string FirstName, int Stars,
    string Text, bool IsHidden);

public interface IDashboardService             // Admin
{
    Task<DashboardData> GetAsync(Actor a, int? hotelId, DateOnly? from, DateOnly? to, CancellationToken ct); // inclusive
}
public sealed record DashboardFigures(decimal OccupancyPercent, int BookedRoomNights, int AvailableRoomNights,
    decimal Revenue, decimal Tax);
public sealed record DashboardData(DateOnly From, DateOnly To, DashboardFigures Total,
    IReadOnlyList<HotelFigures> ByHotel, bool EmailEnabled, int EmailFailedCount);
public sealed record HotelFigures(int HotelId, string HotelName, DashboardFigures Figures);

public interface IAccountService               // both hosts
{
    Task<AccountResolution> ResolveAsync(string providerKey, ClaimsPrincipal principal, CancellationToken ct);
    Task<Me> GetAsync(AccountResolution account, CancellationToken ct);
    Task<Me> UpdatePhoneAsync(AccountResolution account, string? phone, CancellationToken ct);
}
public sealed record AccountResolution(string ProviderKey, LinkStatus LinkStatus, Actor? Actor, string? Name, string? Email);
```

- `Version` is the base64 row version. A stale one gives `status_changed` (booking) or `not_allowed` with "changed since you opened it" (room, hotel).
- Email is "enabled" when `Email__Host` is set; both hosts get that one setting.
- API controllers call `IAccountService` for E2 and E3, and one use-case class per endpoint for E4 to E15 (section 2.2). `Guest` endpoints pass the same `Actor`; public ones pass none.

### 5.6 Differences from ux.md

| ux.md | Contract | Why |
|---|---|---|
| `bookings[]`, `rooms[]`, `reviews[]` with `page`, `totalCount` | `PagedResult.items` | One shape for every list |
| Image `id` | `fileName` | Uploads exist before the room is saved |
| `blockedReason` (one) | One reason per action | Check-in and cancel can be blocked for different reasons |
| `emailOutcome` (one) | Two outcomes | A booking can have two messages |
| `guestName`, `guestEmail` on the room page | From `GET /api/me` | Already loaded |
| `reference` example `1042` | `HB-001042` | Recognisable in email and conversation |
| Search has no paging | 50 a page, `totalCount` | NFR-4 |
| Admin profile | `IAccountService` in process | No admin API |

Everything else in ux.md is supplied as named there.

## 6. Bookings and payments

### 6.1 Availability

A booking blocks when its status is Confirmed or CheckedIn, or Pending with `HoldExpiresUtc > now`, and `CheckIn < requestedOut AND requestedIn < CheckOut`. One expression, `BookingRules.Blocks(checkIn, checkOut, nowUtc)`, serves search, quote, checkout and every confirmation. Inside a lock, `nowUtc` must be read after the lock is granted (6.2). The lapsed-hold test is in the query, so correctness never depends on the worker.

Money: `BookingRules.Price` is the only calculation; tax is `Math.Round(x, 2, MidpointRounding.AwayFromZero)`. "Today" comes from `HotelClock.Today(timeZoneId)` over `TimeProvider`. Permitted actions and reasons come from one pure function in `BookingRules`, used by both the DTOs and the use cases.

### 6.2 Double-booking prevention

Checkout, every confirmation, every expiry (worker, abandon, failed checkout) and moving a room to another hotel serialise on the room row through one helper, `RoomLock.RunAsync(roomId, work)`:

```sql
BEGIN TRANSACTION;                    -- BeginTransactionAsync(IsolationLevel.ReadCommitted), always explicit
SELECT Id FROM HotelRooms WITH (UPDLOCK, ROWLOCK) WHERE Id = @roomId;   -- held until commit
-- no row returned: not_found
-- now = TimeProvider.GetUtcNow()     -- only here, never before the lock
-- load room, hotel and booking, test for overlap, INSERT or UPDATE
COMMIT;
```

- **Clock after the lock.** Otherwise a confirmation could read the time while its hold is live, wait, and confirm after another checkout has seen the hold lapse and taken the dates. As a second barrier the overlap test, excluding the booking itself, runs on every confirmation, live holds included.
- **Nothing stale.** When starting from a booking, read its `RoomId` by projection, lock, then load entities. Nothing tracked before the lock is reused.
- **Retry.** On `DbUpdateConcurrencyException` the whole unit runs again with a new context, up to 3 times. This is for system work; a person's action gets `status_changed` instead.
- **Moving a room** between hotels takes the same lock before checking that it has no bookings (HT-04).
- `UPDLOCK` is held to the end of the transaction, so the second caller waits, then sees the first booking. It is correct with `READ_COMMITTED_SNAPSHOT` on or off because the overlap test is a later statement. Snapshot isolation must not be used here.
- Lock order is always room, then booking. No network call happens inside the transaction. EF Core's automatic retry strategy is not enabled, since it conflicts with explicit transactions.
- Rejected: serializable isolation (deadlocks under contention), an application lock (same effect, less visible), a night-per-row table with a unique key (strongest guarantee, but more rows and code to keep in step; the fallback if a path without the lock ever appears).

Other booking changes use `RowVersion`: load, check the rule, save. `DbUpdateConcurrencyException` becomes `status_changed` (S2-04).

### 6.3 Checkout (E9)

1. Validate dates and guests against the hotel's date and room. Take identity, rate, tax and window from the server.
2. In the locked transaction: if the caller has a live hold for the same room and dates, resume it. Otherwise test overlap and insert Pending with `HoldExpiresUtc = now + 30 min`.
3. Outside the transaction: create the Stripe Checkout Session: one card line item for `Total`, `client_reference_id` and metadata = booking id, return addresses `{Guest}/booking/{id}` and `{Guest}/booking/{id}?cancelled=true`, idempotency key `hms-checkout-{id}`. Save the session id and URL and return.
4. Handle the outcome:

| Outcome | Action |
|---|---|
| Session returned | Save id and URL. If the save loses a row version race, reload: same session and still Pending returns it; no longer Pending expires the session at Stripe and returns 409 |
| 409, key in use: the other identical request is still running | Change nothing. Wait and retry with the same key and parameters for up to 10 s, checking the booking for a stored session each time. If still unresolved, return 503 and leave the hold to the other request |
| Definite refusal (other 4xx) or not configured | Reload. If `StripeSessionId` is null and it is still Pending, set Expired and settled; otherwise return the stored session |
| Timeout, connection error or 5xx after the client's retries: outcome unknown | As the row above, but **never set settled** |

The payment address is given out only after the session id is stored, so a session that was never stored cannot be paid. The worker settles such a booking once `HoldExpiresUtc + 5 min` has passed, and a notice for it would still find the booking through its metadata. Releasing the hold after a timeout is required by M4-10 and is safe for a parallel request, because the change applies only while no session is stored, under the room lock and row version.

This follows Stripe's guidance: a 409 means another request with the same key is executing, so wait and retry with the same key; a timeout or 5xx leaves the outcome unknown ([docs](https://docs.stripe.com/error-low-level.md)).

Two identical requests at once therefore resolve to one booking and one session. All session parameters are derived from the booking, so a repeat always matches the first request. Stripe requires `expires_at` to be at least 30 minutes after creation ([docs](https://docs.stripe.com/api/checkout/sessions/create)), so the session is set to expire 5 minutes after the hold, and the system expires it itself when the hold ends. Money arriving in between follows the late payment rule.

The browser is redirected to `paymentUrl`. `Stripe.js` and `StripePayment.js` are removed; no publishable key is needed.

### 6.4 Verification and confirmation

`ProcessSession.HandleAsync(sessionId, ct)` in `Business/Payments` is the only code that confirms a booking. Four callers: webhook, the return page (E12, `CheckPayment`), abandon (E13, `AbandonCheckout`) and the hold worker (`SettleHold`). Webhook content is never trusted beyond the id: the session is always fetched from Stripe.

1. Fetch the session. Require `payment_status = paid`, currency `usd`, `amount_total` equal to the booking total in cents, and matching booking id. Otherwise log and change nothing.
2. Read `RoomId` by projection, lock the room row, read the clock, then load the booking (6.2).
3. Already received (`PaymentReceivedUtc` set): no change.
4. Test for overlap with other blocking bookings, always.
5. Pending with a live hold and dates free: Confirmed.
6. Expired, or Pending with a lapsed hold: Confirmed if the dates are free, the room and hotel are active and check-in is not past.
7. Anything else: Expired with `RefundState = Pending`.
8. Save payment references, history and (when confirmed) the confirmation email row in the same transaction.

Exactly once follows from the room lock, step 3 and the unique `(BookingId, Kind)` email index.

**Abandon (E13).** Expire the session at Stripe. If it turns out paid, run the steps above. Otherwise the booking becomes Expired. If Stripe is unreachable it still becomes Expired and the worker settles the session later.

### 6.5 Workers (API only)

| Worker | Interval | Work |
|---|---|---|
| Hold | 30 s | `SettleHold`. For lapsed Pending: expire the session at Stripe, process it if paid, else set Expired. For Expired bookings not yet settled: check again until paid or expired, or settle after the time limit when no session was stored (6.3). Every write goes through `RoomLock` and re-checks the state inside it; Stripe is called before, never inside, the lock. Legacy rows are already settled and are skipped |
| Refund | 10 s | `ProcessRefund`, section 6.6 |
| Email | 10 s | Section 6.7 |

The hold worker also covers a lost webhook. The guest of M4-05 is therefore confirmed at latest shortly after the hold ends, even with no webhook configured. Each worker takes small batches, saves per booking and survives a single failure. The design assumes one API instance; row versions keep a second one safe but noisy.

### 6.6 Refunds

Cancelling a paid booking ("paid" as defined in 3.1, so migrated paid bookings count) sets Cancelled and `RefundState = Pending` in one save. The worker then:

1. If `RefundId` is set, retrieves that refund and does not create another: `succeeded` goes to step 3; `pending` or `requires_action` stays Pending and is checked again after 1 min, 10 min, then hourly; `failed` or `canceled` becomes Failed with Stripe's reason.
2. Finds the payment intent, through the session for migrated orders. No payment: Failed, "No payment found at Stripe". A migrated session must also match the booking total, because the old browser supplied its id; a mismatch, or an intent already used by another booking (unique index), becomes Failed for an Admin to check.
3. Lists the intent's refunds. Remaining = received minus those that are `succeeded`, `pending` or `requires_action`; `failed` and `canceled` ones do not count. Nothing remaining: Refunded if all counted refunds succeeded, otherwise store the open refund's id and stay Pending. This also covers refunds made in the Stripe console.
4. Requests the remaining amount with idempotency key `hms-refund-{bookingId}-{RefundAttempt}`, stores `RefundId` and applies the status as in step 1.
5. Unreachable or 5xx: tries again after 10 s, 30 s, 2 min, 10 min, always from step 1 and with the same key, then Failed, "Stripe could not be reached".

Admin retry is allowed only from Failed. It clears `RefundId`, increments `RefundAttempt` and returns to Pending. Money cannot leave twice: step 3 reads Stripe first, the key removes duplicates, and Stripe itself refuses to refund more than remains ([docs](https://docs.stripe.com/api/refunds/create)). An "already refunded" error returns to step 3.

### 6.7 Email

- One abstraction, `IEmailSender`, with one MailKit implementation. Mailpit and Mailjet differ only in configuration: `Email__Host`, `Port`, `Security` (`None` or `StartTls`), `Username`, `Password`, `FromAddress`, `FromName`. `None` is refused outside Development.
- The outbox row is written with the booking change. The worker marks it Sending, sends, marks it Sent. A definite failure is retried up to 5 times, then Failed. A row left in Sending by a crash becomes Failed ("outcome unknown") and is not resent, because a duplicate is worse than a visible gap under EM-01.
- No host: the row becomes Off and is not sent later. Messages for later bookings go out once a host is set. No email address: Failed with that reason.
- Text and simple HTML, all values encoded.

### 6.8 Stripe only

The application always uses Stripe. There is no simulated payment, no provider switch and no `/dev/checkout` page (user decision, 2026-12-24).

- `StripePaymentGateway` is the only implementation of `IPaymentGateway` in the application. The interface stays, because `Business` must not reference Stripe (2.2).
- Local work and hands-on tests use a Stripe **test** key (`sk_test_...`) from `.env`, with Stripe's test cards.
- Without a key the app starts and checkout returns 503 (M4-10, M6-03).
- Webhook signatures are tested against the real Stripe.net verifier with a local secret.
- Real webhooks locally: the optional compose profile `stripe` runs the Stripe CLI and forwards to `http://hms-api:8080/api/payments/stripe-webhook`.
- Unit and integration tests replace the gateway with a double that exists only in the test projects, because the outcomes of 6.3 (key in use, refusal, timeout) cannot be produced on demand at Stripe. No test double is shipped or selectable by configuration.

### 6.9 Dashboard

Booked nights are nights of Confirmed, CheckedIn and CheckedOut bookings inside the period. Available nights = currently active rooms of the selected hotels x days. Revenue = nightly rate x booked nights. Tax per booking = tax x (nights inside / nights), rounded half-up. Migrated bookings without a rate use subtotal / nights. Bookings with invalid dates are left out. Percentages have one decimal and may exceed 100 if rooms were deactivated later. No active rooms gives 0.

## 7. Images

- Volume `hms-images`: read-write in admin and setup, read-only in the API, which serves `/images/{fileName}` at `http://localhost:5101`. Both sites use that address (`Images__PublicBaseUrl`), so images do not depend on the admin site.
- Validation: extension jpg, jpeg or png; at most 5 MB, enforced while reading; first bytes match the JPEG or PNG signature and the extension's type. Names are random; the original name is never used in a path. Served with `nosniff` and a fixed content type.
- Uploading writes the file. Saving the room writes the list. Removed files are deleted after the save commits. Files referenced by no room and older than 24 hours are deleted when the admin site starts.
- Paths use `Path.Combine` on `Images__Root` (`/data/images`).

## 8. Failure handling and observability

- One exception handler in the API and one in the admin host map `AppException` to its code and everything else to 500 with generic text. The reference id is the trace id, logged with the exception. Developer exception pages are removed.
- Database down: rooms and bookings return 500 with a reference; `/health/ready` is 503; `/health/live` stays 200. Provider down: only sign-in fails, since signing keys are cached and public endpoints need none. The admin sign-in route catches the metadata failure and shows the "unavailable" panel.
- Outgoing calls: 10 s timeout for Stripe and SMTP; Stripe.net's own network retries are left at 2.
- Logs are JSON on the console, ready for the shared ELK if wanted. Events of NFR-5 have fixed event ids. Never logged: tokens, authorization headers, email addresses, webhook bodies, connection strings. `Microsoft.IdentityModel` personal data logging stays off.
- Startup validation (`ValidateOnStart`) names a missing setting, never its value.

| NFR | Approach |
|---|---|
| 1 Security | Sections 4 and 6; HTTPS redirection, HSTS and secure cookies outside Development; CORS limited to `Cors__GuestOrigins`; containers run as non-root |
| 2 Privacy | Logging rules above; reviews store a first name only |
| 3 Accessibility | Components from ux.md; axe on every screen; keyboard journeys in Playwright |
| 4 Performance | Indexes in 3.1, server paging, projections instead of loaded graphs; a test with 5 hotels, 100 rooms, 10,000 bookings measures the 95th percentile |
| 5 Logging | Event ids for refusals, links, status changes, notices, failures |
| 6 Configuration | Environment variables and git-ignored files; samples hold placeholders |
| 7 Portability | Linux images only; `Path.Combine`; IANA zones |
| 8 Availability | Failure isolation above |

## 9. Docker

### 9.1 Services

| Service | Image | Host port (127.0.0.1) | Volumes | Health |
|---|---|---|---|---|
| `hms-api` | build, `aspnet:11.0` | 5101 | `hms-images:ro` | `/health/ready` |
| `hms-admin` | build, `aspnet:11.0` | 5102 | `hms-images`, `hms-keys` | `/health/ready` |
| `hms-guest` | build, `nginxinc/nginx-unprivileged:1.30-alpine` | 5103 | | `/healthz` |
| `hms-db-setup` | the API image, profile `setup` | | `hms-images`, `hms-reports` | |
| `hms-stripe-cli` | `stripe/stripe-cli`, profile `stripe` | | | |

- Project name `hms`. Every service name starts with `hms-` because the network is shared and a plain `api` could collide with another application.
- `networks.default` is `infrastructure_default`, external. The file declares no SQL Server, Keycloak or Mailpit.
- Database `HotelManagementSystem` unless `HMS_DB_NAME` says otherwise. SqlClient encrypts by default, so the local connection string uses `TrustServerCertificate=True`; this is for development only.
- .NET images have no `curl`. Health checks run `dotnet <app>.dll --healthcheck`, a small self-request in `Program.cs`.
- Volume folders are created and owned by the app user in the Dockerfiles, so a new named volume is writable. `hms-keys` holds the admin data protection keys. The API's keys are not persisted, so confirmation and reset links from the old account emails stop working when its container is recreated. This ends in slice 2, which removes those emails; nothing else in the API needs the keys.
- `docker-compose.override.yml` is removed and the `.dcproj` updated to match.

### 9.2 Dockerfiles

- API and admin: SDK 11.0 build stage, restore from copied project files, publish, `aspnet:11.0`, `USER $APP_UID`, port 8080. The default image has ICU and time zone data; do not use a chiseled variant without checking both.
- Guest: SDK 11.0 publish, static files into nginx.

### 9.3 Guest configuration at runtime

The guest site needs one value: the API address, key `Api:BaseAddress`, including the `/api/` path (`http://localhost:5101/api/`). The policy below uses only its origin (`{api}`), because images are outside `/api/`. A start script writes `appsettings.json` from `GUEST_API_BASE_URL` to a temporary folder and nginx serves it at `/appsettings.json` with `no-store`. The published `.gz` and `.br` copies of that file are deleted in the Dockerfile, or nginx would serve the old value. Everything else comes from `GET /api/config`, fetched before the host is built. If that fails, the app still starts and shows its error state.

nginx also sends the SPA fallback, long caching for fingerprinted files, and this policy: `default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data: {api}; connect-src 'self' {api} {GUEST_CSP_ORIGINS}; frame-src {GUEST_CSP_ORIGINS}; object-src 'none'; base-uri 'self'; frame-ancestors 'self'`. The silent renewal frame returns to the site itself, hence `frame-ancestors 'self'`. Until slice 3 `GUEST_CSP_IMG_ORIGINS` also allows the admin site's address, which still serves the images. If the build emits an inline import map, add its hash rather than `unsafe-inline` **[verify, slice 1]**.

### 9.4 One start command

```powershell
./start.ps1            # -InfrastructurePath, -BackupConfirmed, -ImportImages <folder>, -WithStripeCli
```

1. Create `.env` and `config/*.env` from the samples if missing. Generate the admin client secret and demo passwords. Ask for the SQL Server password (documented in the Infrastructure repository).
2. Run `Start-Infrastructure.ps1 mssql,keycloak,mail`, which starts the Docker engine if needed and leaves running containers alone.
3. Run `scripts/Set-KeycloakRealm.ps1`.
4. `docker compose build`, then `docker compose run --rm hms-db-setup`.
5. `docker compose up -d --wait`, then print the addresses and where the demo passwords are.

It is safe to run again. DK-01 names the profiles `mssql` and `keycloak`; `mail` is now also needed. In slice 1 step 3 only creates the realm; no app uses it yet.

## 10. Tests and CI

| Level | Project | Covers |
|---|---|---|
| Unit | UnitTests | `BookingRules` (dates, overlap, price, transitions, windows, zones), linking decisions, role mapping, image validation, components with bUnit, the dependency rules of 2.2 |
| Integration | IntegrationTests | API through `WebApplicationFactory`, admin services and pages, against SQL Server 2025 in a container. Database per test class, created by the real setup code |
| Identity | IntegrationTests | Keycloak 26.8 in a container with `hms-realm.json`: real tokens, wrong audience, second realm as second provider, refresh refused for a disabled user. Other tests use a local signing key registered as a test provider |
| Upgrade | IntegrationTests | A database at the last 2020 migration with awkward data (duplicate and over-long names, null and long image URLs, orders with unknown users, reversed dates, times not at midnight, negative totals, overlaps, repeated sessions), upgraded twice. Compares row counts of every table and the sum of `TotalCost` with `Total`, before and after |
| End to end | EndToEndTests | Playwright against the compose stack with Stripe test mode: book, late payment, cancel and refund, admin room and booking work, review, sign-in and out, axe on every screen, widths 360, 768 and 1440, keyboard journeys. Journeys that pay skip themselves without a Stripe test key, so also in CI |

- Concurrency tests (M3-07, M4-06, S2-04, RF-03) run real parallel calls against SQL Server and repeat 20 times.
- **Stale clock test (6.2).** With a controlled `TimeProvider` and a second connection holding the room row: (a) start confirming booking A while its hold is live, so that it waits; move the clock past the hold; through the held transaction insert booking B for the same dates and commit; A must end Expired with a refund pending and only B may block. (b) Same without B: A is Confirmed. (c) A live-hold confirmation with an overlapping blocking booking inserted directly must not confirm.
- **Checkout races (6.3).** The test double of the gateway simulates key in use, definite refusal, and a timeout before and after the session was created, each against a parallel identical request. No case may expire a booking whose session is stored, settle an unknown outcome, or leave two sessions.
- **Refunds (6.6).** A pending refund polled several times creates no second refund; a failed one is not counted; a migrated paid booking does start a refund.
- **Cancel by a person with both roles (2.2).** Through E14 the ownership and window checks still apply.
- **Room move.** Moving a room while a checkout runs: exactly one succeeds.
- Every denied cell of requirements section 4 is a row in one data-driven test, over endpoints, admin routes and admin services.
- Documented command: `dotnet test --solution HotelManagementSystem.slnx`. It needs Docker, not the shared services, and never contacts Stripe or a real mail server. End-to-end tests skip themselves unless `HMS_E2E=true`; `scripts/Test-EndToEnd.ps1` sets it and runs them against the running stack.
- In CI only, `.github/ci-infrastructure.yml` starts temporary SQL Server, Keycloak and Mailpit containers under the shared names. It is never referenced by `docker-compose.yml` or `start.ps1`.

`.github/workflows/ci.yml`, on push and pull request to `main`, `permissions: contents: read`, no repository secrets:

1. `build-test`: checkout (v7), setup-dotnet (v6), restore with audit, build, secret scan of the working tree (not history), `dotnet test`.
2. `e2e`: temporary infrastructure, compose stack, Playwright. Uploads traces on failure.

Third-party actions are pinned to a commit. Running CI needs a push, which the user must approve.

## 11. Decisions

| # | Decision | Alternatives rejected | Consequences |
|---|---|---|---|
| D1 | .NET 11 | .NET 10 LTS (user choice) | Same end date as .NET 10; next upgrade by November 2028 |
| D2 | Admin uses `Business` in process; API is guest-only | Admin through the API: twice the contracts and a second token flow | Smaller attack surface. Admin and API must be released together. Rules live in `Business`, not controllers or pages |
| D3 | Keep the projects, turn `Common` into contracts, add one component library | Merge `Business`, `DataAccess`, `Common` | Few moves; the compiler stops the WASM app from reaching EF Core. The library avoids two copies of about 15 components and the tokens |
| D4 | PKCE public client in WASM | BFF (4.1) | Tokens in the browser for 5 minutes. Revisit before any public deployment |
| D5 | Validate configured issuers directly, broker the rest in Keycloak | Broker only (breaks ID-02); custom token exchange (own security code) | Clear limits, stated in 4.2 |
| D6 | Provider settings live in the API and are fetched by the guest site | Duplicate them in the guest container | One place to change; the API must be up to sign in |
| D7 | Realm file and script in this repository, applied over REST | Import folder in Infrastructure (skips existing realms) | Repeatable. Needs Keycloak admin sign-in locally |
| D8 | Keep Identity tables, drop Identity services | New user tables; keep Identity and external login | No data moves. A package remains for mapping only |
| D9 | Room row lock with `UPDLOCK` | See 6.2 | Bookings for one room are serialised; different rooms never wait |
| D10 | Database as the queue for refunds and email | Message broker, Hangfire | No new infrastructure; up to 10 s delay |
| D11 | Hosted Checkout by redirect to the session URL | Stripe.js redirect, embedded form | No third-party script on the site |
| D12 | One-shot setup container | Migrate at app start | Two hosts never race; a failed upgrade stops before the apps start |
| D13 | Built-in OpenAPI plus Swagger UI | Full Swashbuckle | One UI package; authorised calls through PKCE |
| D14 | Blazor work goes to `backend-engineer-api` | `frontend-developer` | That agent's own description excludes Blazor and it covers Angular and React. This work is C#, Razor and in-process services. Use separate runs for the guest and admin sites; `ui-ux-designer` reviews each slice |
| D15 | Vertical slices inside `Business`: one plain class per guest operation and per booking or payment action, with shared booking rules, from slice 2 (2.2). **Approved by the user on 2026-12-23** | One service per feature for everything (large booking and payment files); strict VSA (admin operations have no endpoint, and rules that must exist once get copied); Clean Architecture (hides the SQL lock that correctness depends on); a mediator library; minimal APIs | Two shapes, use cases and admin services, separated by one written rule. Boundaries inside `Business` are held by a test, not the compiler. Old code is replaced, not converted |

## 12. Task breakdown

### 12.1 Owners

| Short name | Agent | Files it owns by default |
|---|---|---|
| DB | database-engineer | `DataAccess/**` except the project file |
| PLT | backend-engineer-platform | All `.csproj`, `.slnx`, `global.json`, `Directory.*.props`; `appsettings*.json` of API and admin; `Program.cs` of API and admin; `Api/Infrastructure/**`; `BlazorServer/Auth/**`; `BlazorWasm/Auth/**`; `Business/Payments/**`; `Api/Controllers/PaymentsController.cs` (E12, E13, E16) |
| API | backend-engineer-api, run 1 | `Common/**`; `Business/**` except `Payments`, so including `Business/Shared/**`; `Api/Controllers/**` except `PaymentsController.cs` |
| GUI | backend-engineer-api, run 2 | `BlazorWasm/**` except `Auth`, project file, Docker files; `HotelManagementSystem.Components/**` |
| AUI | backend-engineer-api, run 3 | `BlazorServer/**` except `Program.cs`, `Auth`, `appsettings*.json`, project file, Dockerfile |
| OPS | devops-engineer | Dockerfiles, `BlazorWasm/docker/**`, compose files and `.dcproj`, `.dockerignore`, `.gitignore`, `.env.example`, `config/**`, `infra/**`, `scripts/**`, `start.ps1`, `.github/**`, `README.md` |
| QA | qa-automation | `tests/*IntegrationTests/**`, `tests/*EndToEndTests/**` except project files |

Unit tests: `tests/HotelManagementSystem.UnitTests/{Business: API, Architecture: API, Platform: PLT, Setup: DB, Guest: GUI, Admin: AUI}`; PLT writes the tests of `Business/Payments` in `Platform`. `Api/Infrastructure/Shared` affects the admin site, so PLT tells AUI before changing it. Project names above are shortened: `Api`, `BlazorServer`, `BlazorWasm` mean the `HotelManagementSystem.*` folders. To change a file you do not own, ask its owner. In every slice the API contracts (`Common`, admin interfaces, use-case signatures) and DB entities are written first; the others then work in parallel.

### 12.2 Slice 1: Platform

| Task | Owner | Work | Depends | Criteria |
|---|---|---|---|---|
| 1.1 | PLT | Target .NET 11, packages, new projects, `Program.cs` hosting, error handling, health, CORS, startup validation, SMTP sender replacing Mailjet (the old account mails go to Mailpit until slice 2), log setup, `--setup` and `--healthcheck` | | M1-01, M1-02, M2-10, M2-11, M2-12 |
| 1.2 | DB | `Net11Baseline`, setup runner, backup guard | 1.1 | DK-02, M6-04 (base) |
| 1.3 | API | Move DTOs to `Common`, delete `KeyVault`, replace AutoMapper by hand mapping, camelCase JSON, Stripe.net 53 with session URL redirect | 1.1 | M1-02, M2-12 |
| 1.4 | GUI | Component library with tokens, base styles, fonts, shell parts; guest shell and home look; remove the WASM reference to `Business` and all CDN assets | 1.3 | UX for shell |
| 1.5 | AUI | Admin shell on the new hosting model; replace abandoned packages; existing pages keep working | 1.1, 1.4 | UX for shell |
| 1.6 | OPS | Docker files, compose, `start.ps1`, realm file and script, CI, README start section | 1.1 | M1-03, DK-01, DK-02, CI-01, CI-02 |
| 1.7 | QA | Record current behaviour first; container fixtures; smoke, error and CORS tests; end-to-end skeleton | 1.1 to 1.6 | M7-01, M2-10, M2-11 |

### 12.3 Slice 2: Identity

| Task | Owner | Work | Depends | Criteria |
|---|---|---|---|---|
| 2.0 | PLT, then API | **First.** PLT adds ArchUnitNET to `Directory.Packages.props` and the unit test project; API writes the architecture test with the feature rules of 2.2, or the source scan if the package cannot read .NET 11 assemblies | | Supports D15 |
| 2.1 | API | Account contracts, `Actor`, `AccountService`, role mapping, E1 to E3; `Errors` and `BookingId` on `AppException` (5.5). Remove `AccountController` and `UserRepository`. Orders take the user from the token. Replace the two "mark paid" and "mark booked" endpoints with a temporary `POST /api/roomorder/{id}/verify` that checks the session with Stripe (removed in slice 4) | 2.0 | ID-04 to ID-07, M2-03, M2-04, S3-01 |
| 2.2 | DB | `ProviderIdentity`, `identity` step, login mapping | | DM-1, DM-5, DM-7, ID-07 |
| 2.3 | PLT | API schemes and policies; admin OpenID Connect, ticket store, renewal; WASM auth library setup, provider choice, token handler; OpenAPI sign-in; field errors in the exception handler; remove `RoleSeeder` (the SMTP sender stays for slice 5) | 2.1 contracts | ID-01 to ID-03, ID-08, M5-06, M5-16, S3-03, S3-04, DK-03 |
| 2.4 | GUI | G8, G9, session banner, menu; delete old account pages and Facebook scripts | 2.3 | ID-01, ID-06 to ID-08, S3-01 |
| 2.5 | AUI | Admin landing, access denied, A8; delete old account pages | 2.3 | ID-01, M5-06, S3-01 |
| 2.6 | OPS | Final realm, demo users, Google provider (4.8), provider samples, "add a provider" guide with Google setup steps | | ID-02, ID-09, ID-10, DK-03 |
| 2.7 | QA | Keycloak tests, second realm, permission matrix for this slice, linking, renewal; brokered sign-in and linking with a second realm standing in for Google; real Google sign-in checked by hand with the user | 2.1 to 2.6 | all of the above |

### 12.4 Slice 3: Catalogue

| Task | Owner | Work | Depends | Criteria |
|---|---|---|---|---|
| 3.1 | DB | `Catalogue` with name shortening and image URL checks, `catalogue` step, `demo-seed` | | DM-1, DM-8, HT-04, M6-02 |
| 3.2 | API | `RoomLock`, `HotelClock` and `BookingRules` with `Price` only (`Business/Shared`; E4 to E6 already need today's date and prices) and the architecture check for the lock; hotel, catalogue, room and image services, room move under the lock; use cases `GetSearchOptions` (E4), `SearchRooms` (E5, without dates), `GetRoom` (E6); delete the room and image repositories once 3.5 no longer uses them; keep the old order endpoints working | 3.1 entities | HT-01, HT-02, HT-04, AM-01 to AM-03, M5-09 to M5-15, S4-01, S4-02 |
| 3.3 | PLT | E17 static files, image options, registrations | 3.2 | M5-14 |
| 3.4 | GUI | G2 with filters, G3 information part, `Gallery`, `FilterPanel` | 3.2 contracts | AM-02, AM-03, S4-01, S4-02, HT-02 |
| 3.5 | AUI | A2 to A5 | 3.2 contracts, 3.4 components | HT-01, AM-01, M5-09 to M5-15 |
| 3.6 | OPS | Image volume, `-ImportImages`; remove the temporary `ImageUrl` and `GUEST_CSP_IMG_ORIGINS` settings | | M5-14, DK-03 |
| 3.7 | QA | Service, upload, conflict and migration tests | 3.1 to 3.5 | all of the above |

### 12.5 Slice 4: Booking and payment

| Task | Owner | Work | Depends | Criteria |
|---|---|---|---|---|
| 4.1 | DB | `Bookings` migration (user key order, hand-checked renames, checks, indexes, settled legacy rows), `bookings` step and report lists | | DM-1 to DM-4, DM-6 |
| 4.2 | API | **First:** contracts of 5.4, the rest of `BookingRules` (availability, `IsPaid`, permitted actions, status changes with history) and its architecture check, `CurrentStatus` on `AppException`. Then search dates and the use cases `GetQuote` (E7), `CreateBooking` with the outcome table of 6.3 (E9), `GetBooking` (E11); delete old order code | 4.1 entities; `CreateBooking` needs `IPaymentGateway` from 4.3 | M3-01 to M3-08, M4-01 to M4-03, M4-10, M2-05, TX-01, TX-02, HT-03, M5-08 |
| 4.3 | PLT | **First:** `IPaymentGateway` with typed outcomes (session, key in use, refused, unknown). Then the `StripePaymentGateway` (in `Api/Infrastructure/Payments`), the use cases `ProcessSession`, `CheckPayment` (E12), `AbandonCheckout` (E13) and `SettleHold`, `PaymentsController` with E16, and the hold worker | "First" part: none. Rest: 4.2 contracts, `BookingRules` and the `GetBooking` signature | M4-03 to M4-10 |
| 4.4 | GUI | G1 to G4, `DateRange`, `Folio` | 4.2 contracts | M3-08, M4-01, M4-04, M4-09, M4-10, M5-08, TX-01 |
| 4.5 | OPS | Payment settings, Stripe CLI profile | 4.3 | M4-05 |
| 4.6 | QA | Stale clock test, checkout races, concurrency, time zone, webhook signature, late payment and upgrade tests; booking journey | 4.1 to 4.4 | M3, M4, TX, HT-03, DM |

A late payment that cannot be confirmed is stored as "refund pending" in this slice and processed from slice 5.

### 12.6 Slice 5: Booking lifecycle

| Task | Owner | Work | Depends | Criteria |
|---|---|---|---|---|
| 5.1 | DB | `Emails` | | EM |
| 5.2 | API | Use cases `ListMyBookings` (E10), `CancelBooking` and `GetMyBooking` (E14), `CheckInBooking`, `CheckOutBooking`, `RetryRefund`; `BookingAdminService`; email texts | 5.1 entities | S1-01 to S1-03, S2-01, S2-02, S2-04, RF-01, TX-01 |
| 5.3 | PLT | `ProcessRefund`, refund and email workers, refund notices | 5.1, 5.2 contracts | RF-01 to RF-03, EM-01 to EM-03, M4-08 |
| 5.4 | GUI | G5, refund states of G4 | 5.2 contracts | S1-01 to S1-03, M4-08 |
| 5.5 | AUI | A6 | 5.2 contracts | S2-01, S2-02, S2-04, RF-02, EM-03 |
| 5.6 | OPS | Mail settings, including `Email__Host` for `hms-admin` (5.5), and Mailjet guide | | EM-03 |
| 5.7 | QA | Refund and cancel races, cancel by a person with both roles, pending, failed and console refunds, refund of a migrated booking, email outcomes read from Mailpit or a capture server, admin journey | 5.1 to 5.5 | S1, S2, RF, EM, M4-08 |

### 12.7 Slice 6: Insight and release

| Task | Owner | Work | Depends | Criteria |
|---|---|---|---|---|
| 6.1 | DB | `Reviews`, `demo-reviews` step, query plans for NFR-4 | | RV, M6-02 |
| 6.2 | API | Use cases `ListRoomReviews` (E8) and `AddReview` (E15); `ReviewAdminService`, `DashboardService` | 6.1 entities | RV-01 to RV-03, DB-01, DB-02 |
| 6.3 | GUI | G6, G7, reviews in G2 and G3, accessibility fixes | 6.2 contracts | RV, UX-01 to UX-03 |
| 6.4 | AUI | A1, A7, accessibility fixes | 6.2 contracts | DB-01, DB-02, RV-03, EM-03, UX-01 to UX-03 |
| 6.5 | PLT | Registrations, missing-setting messages, fixes from the security review | | M6-03 |
| 6.6 | OPS | Complete README: setup, upgrade, backup, restore, keys, providers | | M6-01, DM-6 |
| 6.7 | QA | Full permission matrix, axe and keyboard on every screen, performance, upgrade twice, traceability | 6.1 to 6.6 | M6-01 to M6-04, M7-01, M7-02, UX |

After each slice `code-security-reviewer` reviews (required for 2, 4 and 5) and `qa-functional` explores the running app.

## 13. Coverage

| Group | Where |
|---|---|
| M1-01 to 03 | 1.1, 1.3, 1.6 |
| M2-03, 04, 05, 10, 11, 12 | 2.1, 2.7, 6.7; 4.2; 1.1, 1.3, 1.7 |
| ID-01 to 10 | Slice 2 |
| DK-01 to 03 | 1.6, 2.3, 2.6, 3.6 |
| M3-01 to 08, M4-01 to 10, TX, HT-03 | Slice 4; refund part of M4-08 in 5.3 |
| HT-01, 02, 04, AM, S4, M5-09 to 15 | Slice 3 |
| M5-06, M5-16, S3 | Slice 2 |
| M5-08 | Slice 4 |
| S1, S2, RF, EM | Slice 5 |
| RV, DB, UX, M6, M7-02 | Slice 6 |
| M7-01, CI | 1.6, 1.7, then every slice |
| DM-1, 5, 7 / DM-8 / DM-2, 3, 4 / DM-6 | 2.2 / 3.1 / 4.1 / 1.2, 6.6 |

Every active criterion has a task. These cannot be proven without the owner: a real Stripe payment, refund and webhook; Mailjet delivery; a real third-party provider; CI running on GitHub.

## 14. Risks and assumptions

| Risk | Response |
|---|---|
| Legacy "paid" flags could be set by any user, so migrated Confirmed bookings may be unpaid | Kept as DM-2 requires; a refund checks Stripe first and fails visibly |
| A Stripe test key is in the last commit and stays in history | The owner should roll it in Stripe; rewriting history needs separate approval |
| WASM renewal, CSP and import map behaviour | Marked [verify]; proven in the named slice before screens depend on them |
| The shared SQL Server account can reach other applications' databases | Accepted locally. The app uses only its own database name. A dedicated login is needed for anything beyond a developer machine |
| Slice 1 still has the old security defects | Ports are bound to 127.0.0.1 |
| Rate or tax rounding differs from an external expectation | One function, tested with M4-01 |
| Three runs of one agent type in parallel | File ownership in 12.1 is strict |

Assumptions chosen for minor gaps: search returns 50 a page; an upgraded message that was "Off" is not sent later; the default dashboard month uses the UTC date for all hotels and the hotel's date for one; a type or amenity in use cannot be deleted, including by deleted rooms.

## 15. Open questions

These are written into requirements.md as amendments approved at Gate 2 on 2026-12-23.

| Question | Default |
|---|---|
| Mailpit works locally, so may the realm turn on email verification and password reset now, although AS-16 waits for real mail keys? | Yes, through the single switch in 4.8 |
| Amend ID-01 to say Register is on the guest site only? | Yes |
| Amend DK-01 to include the `mail` profile, and requirements section 10 to say the realm file lives in this repository? | Yes |
