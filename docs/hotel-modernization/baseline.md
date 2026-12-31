# Baseline: original .NET 8 app, observed 2026-12-23

Reference for later checks (slice 1 task 1.7, AC-M7-01). Only observed behaviour is listed.

## How it was run

- Untouched copy of the last commit, built with 0 errors (NU1903 warnings for AutoMapper 13.0.0). Runtime 8.0.34, no roll-forward.
- Windows, `https://localhost`: API 44388, admin site 44314, guest site 44397. SQL Server `localhost,1401`, database `HmsBaseline`, schema from `dotnet ef database update` (6 migrations).
- Mail keys, Stripe key and the hosted database strings were blanked. Outbound HTTP went to a dead proxy.

**The committed app needed these changes to run:**

| Problem | Observed | What was done |
|---|---|---|
| API does not start | `ReflectionTypeLoadException ... Could not load type 'SqlGuidCaster' from assembly 'Microsoft.Data.SqlClient, Version=5.0.0.0'`, thrown by `AddAutoMapper(AppDomain.CurrentDomain.GetAssemblies())` (`Startup.cs:82`). Development: process exits (`Unable to resolve service for type 'AutoMapper.IMapper'`). Production: starts, every request tried returns 500. Same startup exception in an `aspnet:8.0` Linux container. | In the copy only, scanned just the `Business` assembly. **All API results below include this change.** |
| No signing key committed (`AppSettings:SecretKey` empty) | Every request returns 500 `IDX10703 ... key length is zero` | Random key by environment variable |
| No database setup | API against a missing database exits with SqlException 4060 | Ran EF migrations by hand |
| No mail | Signup works but users cannot sign in (email unconfirmed) | Set `EmailConfirmed=1` by SQL |

## API endpoints

Shapes: `Success` = `{Title,StatusCode,SuccessMessage,Data}`; `Error` = `{Title,StatusCode,ErrorMessage}`; `Validation` = problem+json `{errors,type,title,status,traceId}`; `500` = `[Error]` with the full stack trace and server paths. JSON is PascalCase. A 401 has an empty body and `WWW-Authenticate: Bearer`. CORS answers `Access-Control-Allow-Origin: *`.

| Endpoint | Without token | With token / other cases | Result |
|---|---|---|---|
| `GET /` , `GET /swagger/index.html` | 302 to swagger, 200 | | Works |
| `POST account/signup` | 200 `Success`, including `UserRole` `Admin` or `Developer` | Duplicate or weak password: 400 `Error` (messages joined with `</br />`). Missing or mismatched fields: 400 `Validation`. Unknown or missing role: 500, but the user is still created without a role. `Aa1!` accepted | Works; security defects |
| `POST account/signin` | 200 user `{Id,Name,Email,PhoneNo,Token,RefreshToken,Role,UserType}` | 400 `Error`: wrong password or unknown or soft-deleted user (`Username and password does not match`), or unconfirmed email. Empty: 400 `Validation`. No lockout after 8 failures. Role-less user signs in | Works |
| `POST account/SigninWithFacebook` | New email: 200 user with token, no proof asked. Same email with another `FbId`: 200 | Password account: 400 `Invalid UserName or Password`. Empty body: 500 | Works; security defect |
| `POST account/ConfirmEmail` | 400: unknown user `Invalid Information`, bad code `Invalid Operation...`, empty `Validation` | Success path not exercised | Partly |
| `POST account/Refresh` | 200 `Success` with `Data` = user and new tokens | Old or wrong refresh token: 400. Garbage JWT: 400 with library text `IDX12741...`. Expired JWT not tried | Works |
| `POST account/SendResetPasswordLink` | 200 same message for known and unknown email, also when sending fails | Empty: 400 `Validation` | Mail not exercised |
| `POST account/ResetPassword` | Bad token: 400 `Invalid token.</br />`; empty: `Validation` | Success path not exercised | Partly |
| `POST account/ChangePassword` | 401 (bad token too) | 200 `Success`; wrong old password 400 `Incorrect password.</br />` | Works |
| `GET hotelrooms` | 200 array of rooms with `HotelRoomImages[{Id,RoomId,RoomImageUrl}]` | Bad token also 200. Active, not deleted only | Works |
| `GET hotelrooms/{id}` | 401 | 200 any role or none. Inactive or missing: 404 `Error`. **Soft-deleted: 200.** `abc`: 400 `Validation` | Works; defect |
| `POST hotelrooms/mark_as_booked` | 401 | Guest token: 200, sets `IsBooked` for any room. Bare `{Id}`: 400 `Validation` (needs `Name`, `Details`). Unknown id: 400 `Error` | Works; security defect |
| `POST roomorder` | 401 | Any signed-in role: 200 order echo. Accepted: identical or overlapping orders, another or nonexistent `UserId`, `TotalCost` 1, `IsPaymentSuccessful` true, past and reversed dates, inactive room. **Nested `HotelRoom` creates a new listed room.** Missing strings: 400 `Validation`. Unknown `RoomId`: 500 | Works; security defects |
| `POST roomorder/mark_payment_successful` | 401 | Another guest or role-less token: 200, marks paid and returns the order with name and email. Needs `Name`, `Email`, `UserId`, `StripeSessionId` or 400. Unknown id: 400 | Works; security defect |
| `POST stripepayment` | 401 | 400 `Error` `Your API key is invalid, as it is an empty string...` | Stripe not exercised |

## Admin site (BlazorServer)

| Feature / action | Observed | Status |
|---|---|---|
| `/`, rooms, create, logout when signed out | Redirect to `/login` | Works |
| Login as Admin or Developer; logout | Welcome page; logout returns to login | Works |
| Login wrong password | `Username and password does not match` | Works |
| Login as User or role-less | Stays on login, **no message** | Fails |
| Public `/registration` | `User created successfully`, account gets role **Admin** | Security defect |
| Forgot password | Success message shown | Mail not exercised |
| `/confirm-email`, `/ResetPassword` with bad values | `Invalid Information`; reset form renders | Partly |
| Room list | Columns incl. Booked/Free; DataTables; inactive and deleted hidden | Works |
| Create room | `Hotel Room created successfully.`, goes to `/`; button disabled until an image exists | Works |
| Create with empty name and details | Field messages | Works |
| Duplicate name (case, spaces), create or edit | `Hotel Room name is already exists.` | Works |
| Occupancy -1, rate -50, size 0 | **Saved** | Fails |
| Upload `.txt` | `Image uploading failed` | Works |
| Upload 1.6 MB PNG | `Supplied file with size 1681278 bytes exceeds the maximum of 512000 bytes.` | Fails |
| Upload text file renamed `.jpg` | Accepted | Fails |
| Upload two small PNGs | Both stored in `wwwroot/RoomImages`, absolute URL saved | Works |
| Abandoned upload | File stays on disk | Defect |
| Edit rate, remove photo, add photo | Persisted; abandoning a removal keeps the photo. `UpdatedBy` stays NULL | Works |
| Remove the only photo | Update button disabled | Works |
| Edit an inactive or unknown id | Blank "Update" form, no message | Fails |
| Activate, deactivate, free a room | No control | Missing |
| Delete room: cancel / confirm | Dialog; cancel keeps it; confirm soft-deletes | Works |
| Console | 404 for `_content/BlazorInputFile/inputfile.js` | Harmless in these tests |

## Guest site (BlazorWasm)

Facebook SDK was replaced by a stub for the signed-in runs.

| Feature / action | Observed | Status |
|---|---|---|
| Home, carousel, default dates (today, tomorrow) | Render | Works |
| Menu "Register" | `/register`: "Sorry, there's nothing at this address." | Fails |
| `/registration`, duplicate, weak password | Success, `already taken`, rule messages | Works |
| Login unconfirmed / wrong password | API message shown | Works |
| Login, `returnUrl`, logout | Works; local storage cleared | Works |
| Facebook login | SDK blocked: error banner "An unhandled error has occurred" on every page (`FB` / `init` undefined). Real login not tried | Not exercised |
| Forgot password | Success message | Mail not exercised |
| Search with past dates | Accepted | Fails |
| Search end before start (home and rooms) | Toast `End Date must be greater than Start Date`; button stays on "Processing.." | Fails |
| Same-day dates on rooms page | "Days: 0 Amount: 0.00" | Fails |
| Availability by date | Overlapping dates and booked rooms are still listed | Fails |
| Room list anonymous; images from admin site | Listed, images load | Works |
| Book when anonymous | Redirect to login with `returnUrl` | Works |
| Room details | Shows data; prefills name, email, dates | Works |
| Details: inactive or unknown id | `Room details not found` | Works |
| Details: soft-deleted id | Shown and bookable (rate -50) | Fails |
| Details: booked flag | Checkout button disabled | Works as coded |
| Change checkout date on details | **Shown total stays at 3 nights / 330; request sends 1100 (10 nights)** | Fails |
| Checkout, no Stripe key | Stripe error text shown; the form disappears | Stripe not exercised |
| Checkout with the session response stubbed | Unpaid order saved, browser goes to `checkout.stripe.com` (blocked). JS key is the literal `'stripe key'` | Up to payment only |
| `/success-payment` with a stored order, no payment | "Your room is successfully booked with order id 10"; order marked paid, room marked booked | Security defect |
| `/success-payment` with nothing stored | Spinner and error banner (NullReferenceException) | Fails |
| `/failed-payment` | Message shown; stored order and dates are **not** cleared | Partly |
| Real payment, Stripe return URLs | | Not exercised |

## Also not exercised

Mail delivery and links received by mail; Stripe; Facebook; hosted SQL Server; the project's Dockerfiles and compose files; Room list with zero rooms; concurrent edits or bookings.

## Upgrade fixture

`tests/HotelManagementSystem.IntegrationTests/Fixtures/net8-baseline.sql`. Run on an empty database with `sqlcmd -I -d <db> -i net8-baseline.sql`. Restored into a fresh `HmsBaseline` with identical row counts and checksums, then the database was dropped.

| Data | Content |
|---|---|
| Users (12) | Admin 2, Developer 1, User 7, no role 2; 4 unconfirmed, 1 soft-deleted, 1 Facebook. Password of accounts signed up with one: `Demo!Pass1` (`weak4@`: `Aa1!`), fake |
| Rooms (7) | With and without images; 1 inactive, 1 soft-deleted with negative values, 3 booked flags, 1 created through an order |
| Orders (16) | 10 paid, 6 unpaid; past, ending today, in-house, future, overlapping paid pair (room 2), reversed dates, unknown `UserId`, inactive room |
| Other | 6 image rows pointing at `https://localhost:44314/RoomImages/...` (files not included); `ApplicationLog` empty |
