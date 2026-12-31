# UX specification: Hotel Reservation System

Date: 2026-12-22. Implements [requirements.md](requirements.md). Guest site is Blazor WebAssembly, admin site is Blazor Server. Plain CSS with custom properties, no component library. Nothing here has been built or tested; contrast ratios are calculated from the hex values.

Slices (S1-S6) are those in requirements section 6. "AC-" is omitted from criteria IDs. Every screen follows UX-01 to UX-03 in the slice that touches it.

## 1. Direction

- **Guest site: a hotel.** Cool plaster background, deep blue-green ink, brass detail, inscription-style headings. One signature shape, the **arch** (a doorway): it frames room photos and the missing-photo fallback. Prices are set out like a **folio** (the bill at the desk). Left aligned, generous space, no photography needed.
- **Admin site: a working tool.** Same tokens, sans only, dense tables, persistent side navigation, no arches, no decoration. Status is what stands out.
- Nowhere: gradients, card shadows as decoration, all-caps labels, carousels that move by themselves, entrance animations.

## 2. Design tokens

One `tokens.css` referenced by both sites (the sharing mechanism is the architect's choice). Light theme only.

### 2.1 Colour

| Token | Hex | Use | Contrast |
|---|---|---|---|
| `--ink` | #17303A | Text, admin sidebar, guest hero | 13.8 on white, 12.7 on paper |
| `--ink-muted` | #4A5F66 | Secondary text | 6.7 on white, 6.2 on paper, 6.3 on admin bg |
| `--paper` | #F3F6F4 | Guest page background | - |
| `--admin-bg` | #F5F7F8 | Admin page background | - |
| `--surface` | #FFFFFF | Panels, inputs, tables | - |
| `--primary` | #0F5C63 | Primary button, links | white on it 7.7; as link 7.7 on white, 7.1 on paper |
| `--primary-strong` | #0A474D | Hover, active | white on it 10.4 |
| `--brass` | #7A5200 | Stars, accent text, focus ring | 6.9 on white, 6.4 on paper |
| `--brass-light` | #E4BC63 | Accent and focus ring on `--ink` | 7.7 on ink |
| `--on-ink` | #DCE5E7 | Text on ink | 10.8 |
| `--border-control` | #6F868C | Input, checkbox, secondary button borders | 3.8 on white, 3.5 on paper |
| `--border` | #D5DEDC | Dividers only (decorative) | - |
| `--neutral-bg` | #EAEFEE | Neutral badge, disabled fill | muted on it 5.8 |
| `--success` / `--success-bg` | #1E6B3A / #E8F3EC | | 6.5 on white, 5.7 on bg |
| `--warning` / `--warning-bg` | #7A4E00 / #FFF4D6 | | 7.2 on white, 6.6 on bg |
| `--danger` / `--danger-bg` | #A4262C / #FBEDEC | | 7.3 on white, 6.4 on bg |
| `--info` / `--info-bg` | #22558C / #E9F1FA | | 7.7 on white, 6.7 on bg |

Colour never carries meaning alone: every status has a word.

### 2.2 Type

Self-host woff2 (both SIL OFL), Latin subset, `font-display: swap`. No CDN.

- `--font-display`: "Marcellus", Georgia, serif. Guest h1, h2, hotel and room names only. Weight 400; no synthetic bold.
- `--font-body`: "Source Sans 3", system-ui, sans-serif. Everything else, all of admin. Weights 400, 600.
- Money, dates in tables, dashboard figures: `font-variant-numeric: tabular-nums`.

| Token | Size / line height (rem) | Use |
|---|---|---|
| `--text-sm` | 0.875 / 1.25 | Hints, badges, admin table cells |
| `--text-md` | 1 / 1.5 | Body, inputs (16px prevents mobile zoom) |
| `--text-lg` | 1.25 / 1.75 | h3, folio total |
| `--text-xl` | 1.625 / 2 | h2; admin h1 |
| `--text-2xl` | clamp(2rem, 1.4rem + 2.5vw, 3.25rem) / 1.1 | Guest h1 |

Body line length max 68ch.

### 2.3 Space, shape, motion, focus

- Space: `--space-1..8` = 0.25, 0.5, 0.75, 1, 1.5, 2, 3, 4 rem.
- Radius: `--radius-control` 4px; `--radius-panel` 8px (guest), 4px (admin); `--radius-arch` `999px 999px 8px 8px` (image frames, ratio 4:5 on cards, 4:3 on detail with `50% 50% 8px 8px / 30% 30% 8px 8px`).
- Elevation: borders, not shadows. Only dialogs have a shadow: `0 12px 32px rgb(23 48 58 / .25)`; backdrop `rgb(23 48 58 / .6)`.
- Motion: `--motion-fast` 120ms (hover, press), `--motion-med` 200ms (dialog, disclosure), ease-out. Under `prefers-reduced-motion: reduce` all transitions and animations are off, smooth scroll is off, and spinners become the text "Loading".
- Focus: `:focus-visible { outline: 3px solid var(--brass); outline-offset: 2px }`; on ink surfaces use `--brass-light`. Never remove it. `scroll-padding-top` equals header height so focus is not hidden under it.
- Targets: controls min height 44px (guest), 36px (admin, with 8px gaps; 44px below 640px). Never under 24x24.
- Breakpoints: mobile under 640px, tablet 640-1023px, desktop 1024px and up. Guest content max 72rem; admin fluid, max 96rem.

## 3. UI dependencies

| Drop | Replace with |
|---|---|
| Bootstrap 4 CSS and JS, jQuery, Popper | `tokens.css`, `base.css`, scoped `.razor.css`; CSS grid |
| Font Awesome 4, open-iconic | One `Icon` component with about 12 inline SVGs (calendar, user, star, chevron left/right, check, warning, info, close, menu, image, external). `aria-hidden="true"` |
| toastr (CDN CSS and JS) | `Banner` component; no timed toasts |
| DataTables plugin and CSS | Plain `<table>` in Razor, filtering and paging from the API |
| Bootstrap carousel | `Gallery` component (4.4) |
| BlazorInputFile script | Built-in `InputFile` |
| `FacebookLogin.js`, `fbInit.js`, `slide1.jpg`, `slide2.jpg` | Nothing |

`StripePayment.js` stays only if the architecture still needs it. Also remove `maximum-scale=1.0, user-scalable=no` from the guest viewport meta (blocks zoom, fails WCAG 1.4.4) and set `<html lang="en">` on both sites. No CDN assets for UI.

## 4. Components

### 4.1 Common rules (every data screen)

| State | Rule |
|---|---|
| Loading | Skeleton blocks shaped like the content, container `aria-busy="true"`, visually hidden "Loading {thing}". After 10 s add "This is taking longer than usual." and "Try again". A request fails after 30 s. Never spin forever. |
| Empty | Heading, one sentence, one action. |
| Error | `Banner` danger in place of the content, "Try again" button, reference id if supplied. |
| Partial | Secondary data that fails (reviews, filter options, one image) shows its own small error; the rest stays usable. |
| Submitting | Button disabled, `aria-disabled`, label changes ("Saving..."), form fields stay filled. Second submit is ignored. |
| Success | Banner on the destination screen, `role="status"`, dismissible. |

After client-side navigation, focus moves to the new `h1` (`<FocusOnNavigate>`), and `<PageTitle>` is "{screen} - {site name}". Site names: "Hotel Reservations" (guest), "Hotel Admin". Each site has a "Skip to content" link.

### 4.2 Inventory

| Component | Props / content | Variants and states |
|---|---|---|
| `Button` | label, type, busy, disabled | primary, secondary (outline), danger (solid `--danger`, white), link. Hover: `--primary-strong` or `--neutral-bg`. Focus, disabled (`--neutral-bg`, `--ink-muted`), busy |
| `Field` | label, hint, error, required | Label above; hint and error linked by `aria-describedby`; error sets `aria-invalid`, danger border and icon plus text. Optional fields say "(optional)". Default, hover, focus, disabled, read-only, invalid |
| `ErrorSummary` | field errors | Top of form on failed submit, `role="alert"`, receives focus, each item links to its field. Includes server errors by field name |
| `Banner` | tone, title, text, action, referenceId | info, success, warning, danger; dismissible only for success |
| `StatusBadge` | booking status, refund state | Table 4.3 |
| `Folio` | nights, nightlyRate, subtotal, taxPercent, tax, total, currency | full, compact; loading (dashes and "Calculating price"), unavailable |
| `DateRange` | checkIn, checkOut, min, errors | 4.4 |
| `FilterPanel` | options, values | 4.4 |
| `Gallery`, `RoomImage` | images[], roomName | 0, 1, many; broken image |
| `RatingDisplay`, `RatingInput` | average, count / value, error | 4.4 |
| `Dialog` | title, body, confirmLabel, cancelLabel, tone | open, busy, error inside dialog |
| `DataTable` | columns, rows, sort, page, totalCount | loading, empty, filtered-empty, error |
| `Pagination` | page, pageSize, totalCount | Previous, "Page 2 of 9", Next; disabled at ends |
| `Meter` | label, percent, valueText | zero, value |

### 4.3 Status wording

| Status | Guest label | Admin label | Tone |
|---|---|---|---|
| Pending | Awaiting payment | Pending | warning |
| Confirmed | Confirmed | Confirmed | success |
| CheckedIn | Checked in | Checked in | info |
| CheckedOut | Completed | Checked out | neutral |
| Cancelled | Cancelled | Cancelled | neutral |
| Expired | Not completed | Expired | neutral |
| Refund pending | Refund in progress | Refund pending | warning |
| Refunded | Refunded | Refunded | info |
| RefundFailed | Refund delayed | Refund failed | danger |

Refund state is a second badge; None shows nothing.

### 4.4 Accessible patterns

**Date range.** Two native `<input type="date">` in a `<fieldset>` with legend "Your stay", labels "Check-in" and "Check-out". No custom calendar. Check-out `min` is check-in + 1, `max` check-in + 30. Changing check-in to on or after check-out moves check-out to check-in + 1 and announces it. Live text below: "3 nights". "Today" belongs to the hotel: where a hotel is known use its `hotelToday` as `min`; on search across hotels set no `min` earlier check and let the server answer.

**Filters.** A `<form>`; nothing applies until "Show rooms". Guests: number input. Max nightly rate (before tax): `inputmode="decimal"`. Hotel and type: `<select>` with "Any". Amenities: checkbox fieldset, legend "Must have all of". "Clear filters" keeps dates. Values live in the URL query so Back, reload and the sign-in return keep them. Desktop: left column. Mobile and tablet: `<details>` summary "Filters (2)". After applying, a `role="status"` line reads "6 rooms available".

**Gallery.** One large image in an arch frame; "Previous photo" and "Next photo" buttons; thumbnail buttons with `aria-current`; counter "2 of 4". Alt "{roomName}, photo 2 of 4". Arrow keys work while focus is inside. No autoplay. One image: no controls. Result and table thumbnails are single images.

**Missing or broken image (`RoomImage` fallback).** Same frame and size, `--neutral-bg` fill, a CSS or inline SVG doorway: inner arch outline in `--border-control`, a small brass circle as the handle, room name below in `--font-display` `--ink`. `role="img"`, `aria-label="No photo of {roomName} yet"`. Also used on image load error. Admin: flat grey square with the image icon and "No photo".

**Star rating.** Input: `<fieldset>` legend "Your rating", five native radios labelled "1 star" to "5 stars", drawn as stars (filled and outline differ by shape), 44px targets, arrow keys native, chosen value also written ("4 of 5"). Display: stars `aria-hidden` plus visible "4.3 out of 5 (12 reviews)".

**Dialog.** Native `<dialog>` opened with `showModal()`. `aria-labelledby` the title. Initial focus on the safe action. Esc and safe button close; backdrop click does nothing. Focus returns to the opener, or to the page `h1` if the opener is gone. Buttons name the action, never "OK". While busy, both disabled; failure shows inside the dialog.

**Tables.** `<caption>` (may be visually hidden), `th scope`, sortable headers are buttons with `aria-sort`. Row action buttons include the subject in their accessible name ("Edit Sea View 2"). Below 768px each row becomes a labelled block (`data-label`), with explicit `role="table|row|cell|columnheader"` so semantics survive `display:block`. No page-level horizontal scroll.

**Charts.** One series per chart, drawn as HTML/CSS bars in `--primary`, value written at each bar, and the same numbers in a table. `Meter` uses `<meter>` or `role="meter"` with `aria-valuetext`. No tooltips-only information, no JS chart library.

**Money and dates.** "397.65 USD", always two decimals. Dates "Tue 12 Jan 2027", never converted between time zones. Timestamps (hold expiry, status changes) show date, time and zone in the browser's local time.

## 5. Layout and navigation

### 5.1 Guest

```
DESKTOP
| Hotel Reservations        Rooms   My bookings   [Name v]           |  visitor: Rooms  [Sign in] [Register]
|--------------------------------------------------------------------|
| content, max 72rem                                                 |
|--------------------------------------------------------------------|
| Prices in USD. Dates are local to each hotel.                      |

MOBILE / TABLET under 768px
| Hotel Reservations      [Menu] |   Menu is a disclosure button (aria-expanded), list pushes content down
```

`[Name v]` is a disclosure: Profile, Sign out. Current page has `aria-current="page"` and an underline.

Routes: `/`, `/rooms`, `/rooms/{id}`, `/rooms/{id}/reviews`, `/booking/{bookingId}`, `/bookings`, `/bookings/{id}/review`, `/profile`, `/sign-in`, plus sign-in callback routes set by the architecture.

### 5.2 Admin

```
DESKTOP (1024+)                              MOBILE / TABLET
| Hotel Admin |  h1          [primary action]|   | [Menu] Hotel Admin     |
| Dashboard   |  toolbar: filters            |   | h1                     |
| Bookings    |  table / form                |   | [primary action]       |
| Rooms       |                              |   | filters (disclosure)   |
| Hotels      |                              |   | rows as blocks         |
| Types and   |                              |
|  amenities  |                              |
| Reviews     |                              |
| ----------- |                              |
| Name        |                              |
| Profile     |                              |
| Sign out    |                              |
```

Sidebar 14rem, `--ink` background. Menu opens a `<dialog>` drawer. **Developer** sees only Rooms, Profile, Sign out and lands on Rooms; Admin lands on Dashboard (before S6: Rooms).

### 5.3 App-level states

| State | Treatment | Criteria |
|---|---|---|
| Guest boot (WASM download) | In `index.html`: site name, progress bar, "Loading the site". After 30 s or failure: "The site didn't load." and Reload | UX-03 |
| Unhandled UI error | Restyle `#blazor-error-ui`: "Something went wrong. Reload the page to continue." Reload, Dismiss (buttons with names) | M2-10 |
| Unhandled API failure | Banner: "Something went wrong on our side. Try again. Reference: {referenceId}" with copy button | M2-10 |
| Admin circuit lost | Restyle reconnect modal: "Connection lost. Reconnecting..."; on failure "Couldn't reconnect. Reload the page. Unsaved changes are lost." | UX-03 |
| Unknown address | "Page not found" and link home (admin: to landing) | ID-07 |

## 6. Flows

### 6.1 Booking (S4; refund S5)

```
Home -> Results -> Room (visitor: sign in first, return to same room and query)
 Room: dates + guests -> server quote -> Folio -> [Continue to payment]
   field errors -> stay, summary (M3-01)
   room taken -> "no longer available", link to results with same dates (M3-07)
   Stripe unreachable -> error, form kept, no hold (M4-10)
   ok -> Stripe page (30-minute hold)
 Stripe success -> /booking/{id}: Checking -> Confirmed | Still pending | Late-payment refunded
 Stripe cancel  -> /booking/{id}: "Payment not completed" -> [Back to room] (M4-04)
 Tab closed     -> My bookings shows Awaiting payment until Confirmed or Not completed
```

Resume: a guest with a live hold who checks out the same room and dates again gets the same booking (FR-4). The room page then shows info "You're already holding this room until {time}." and the button reads "Resume payment".

### 6.2 Cancellation with refund (S5)

My bookings -> Cancel booking -> dialog with refund amount -> confirm -> card updates to Cancelled, Refund in progress -> Refunded on a later load or "Refresh". Failure: Cancelled, Refund delayed; Admin retries. Conflict (status changed meanwhile): dialog shows the message and reloads the card (S2-04). Past window: no button, reason shown.

### 6.3 Review (S6)

My bookings (Completed, no review) -> Write a review -> form -> back to My bookings with success -> visible on room. Refused (already reviewed, wrong status): message and link back.

### 6.4 Sign-in and session (S2)

```
Sign in / Register -> one provider configured: go straight to it
                   -> several: /sign-in chooser -> provider
provider -> "Signing you in..." -> return to the page left (same-origin path only; else home)
  cancelled or failed -> "Sign-in didn't finish." [Try again] [Go home]
  provider unreachable -> message, browsing still works (ID-08)
  cannot link account -> explanation page (ID-06)
Access expires -> silent renewal (S3-03) -> renewal fails -> session-ended message -> Sign in -> return
Sign out -> ends app and provider session -> home with "You're signed out."
```

Unsaved form values (checkout dates, guests) are in the URL and survive re-sign-in. Admin room form cannot keep uploads through sign-in; show the session message before discarding.

### 6.5 Admin

- Room: list -> New or Edit -> save -> list with success. Validation, upload rejection, conflict (M5-11). Deactivate and Delete confirm by dialog.
- Hotel: list -> form -> save. Deactivation confirms. Types and amenities: add, rename, delete in place.
- Bookings: filter -> open -> Check in / Check out / Cancel and refund / Retry refund -> confirm -> detail updates.
- Reviews: list -> Hide or Restore. Dashboard: choose hotel and period.

## 7. Guest screens

### G1 Home and search (S1 look, S4 behaviour) - M5-08, M3-01, M3-02, HT-02

```
DESKTOP                                             MOBILE
|#### ink panel #################  .--.  .--. ####| |# Find a room for your stay #|
|# Find a room for your stay      |  |  |  |  ####| |# Hotel        [Any      v] #|
|#                                |  |  |  |  ####| |# Check-in     [date]       #|
| +-white search bar---------------------------+ | |# Check-out    [date]       #|
| |Hotel[v] Check-in[ ] Check-out[ ] Guests[ ] | | |# Guests       [2]          #|
| |3 nights                     [Search rooms] | | |# 3 nights                  #|
| +--------------------------------------------+ | |# [     Search rooms     ]  #|
```

Arches are decorative SVG (`aria-hidden`), hidden below 768px. Tablet: fields in 2 columns. Defaults: today, 1 night, 1 guest, any hotel. States: hotel list loading (select shows "Loading hotels"); hotel list failed (select shows "Any", search still works); validation; busy "Searching...".

### G2 Results (S3 filters, S4 availability) - M3-03 to 08, AM-02, AM-03, S4-01, S4-02, HT-02

```
DESKTOP                                                  MOBILE
| Rooms for Tue 12 - Fri 15 Jan, 2 guests               || Rooms for 12-15 Jan     |
| [search bar: hotel, dates, guests]  [Search rooms]    || > Change search         |
| Filters        | 6 rooms available                     || > Filters (2)           |
| Max rate [   ] |  .--.  Sea View 2          397.65 USD|| 6 rooms available       |
| Type [Any v]   | |img |  Harbour Hotel      3 nights,  ||    .------.             |
| Must have      | |    |  Double, up to 2    incl. tax  ||   | img    |            |
|  [] Wifi       | '----'  Wifi, Balcony      120.50 USD ||   '--------'            |
|  [] Balcony    |         4.3 out of 5 (12)  a night    || Sea View 2              |
| [Show rooms]   |         Read reviews      [View room] || Harbour Hotel, Double   |
| Clear filters  |----------------------------------------|| 397.65 USD, 3 nights    |
|                |  next room                            || [View room]             |
```

A list of rows, not a card grid. Tablet: filters collapsed, two columns of stacked rooms. Visitor button reads "Sign in to view and book". "Read reviews" opens G7. "no reviews" when count is 0.

States: loading (3 row skeletons); empty, no filters: "No rooms are free for these dates." [Change dates]; empty with filters: "No rooms match your filters." [Clear filters]; no rooms at all: "There are no rooms to book yet."; invalid query: error summary, no results; load error; filter options failed: "Type and amenity filters aren't available right now."

Fields: hotels[id, name]; roomTypes[id, name]; amenities[id, name]; rooms[roomId, name, hotelName, typeName, amenities[], occupancy, imageUrl, nightlyRate, nights, subtotal, taxPercent, tax, total, currency, averageRating, reviewCount].

### G3 Room and booking (S3 info, S4 booking, S6 reviews) - AM-02, M4-01, M4-03, M4-10, M3-06, M3-07, TX-01, RV-03

```
DESKTOP                                                MOBILE
| < Back to results                                   || < Back to results   |
| Sea View 2                                          || Sea View 2          |
| Harbour Hotel, 4 Quay Road                          || Harbour Hotel       |
| .-----------------.      | Your stay                || [gallery]           |
| |    gallery      |      | Check-in [ ] Check-out[ ]|| Your stay           |
| |_________________|      | Guests [v]               || [dates][guests]     |
| [t][t][t]                |--------------------------|| folio               |
| Double, up to 2, 320 sq ft| 3 nights x 120.50 361.50|| Booked for          |
| About this room ...      | Tax (10%)          36.15 || [Continue to pay]   |
| Amenities: list          | Total         397.65 USD || About this room     |
| Reviews 4.3 (12)         | Booked for Name, email   || Amenities           |
|  stars, name, date, text | [Continue to payment]    || Reviews             |
```

Desktop booking column is sticky only if it fits the viewport. Tablet: single column, gallery first.

- Name and email come from the account, read-only.
- Note under button: "Free cancellation until {cancelByDate}. We hold the room for 30 minutes while you pay." If that date has passed: "This booking can't be cancelled online."
- Price updates on any date change from the server; button disabled while calculating; folio `aria-live="polite"`. Never show a stale total.
- States: page skeleton; not found or inactive: "This room isn't available." [See other rooms]; dates unavailable: warning "Not free for these dates. Change them or see other rooms." button disabled with that text linked by `aria-describedby`; guests over occupancy: field error; busy "Opening payment..."; reviews loading, empty ("No reviews yet."), failed ("Reviews couldn't be loaded." Try again).

Fields: roomId, name, hotelName, hotelAddress, hotelToday, typeName, amenities[], details, sizeSqFt, occupancy, images[url]; quote: available, nights, nightlyRate, taxPercent, subtotal, tax, total, currency, cancellationWindowDays, cancelByDate, activeHold{bookingId, holdExpiresAt}; guestName, guestEmail; averageRating, reviewCount, reviews[firstName, stars, text, date]. Checkout sends only roomId, checkIn, checkOut, guests; receives paymentUrl, bookingId or an error code.

### G4 Booking result (S4, late refund S5) - M4-04, M4-05, M4-06, M4-08, M4-09

```
BOTH (one column, max 36rem, centred panel, text left)
| [status icon] Your room is booked            |
| Booking {reference}                          |
| Sea View 2, Harbour Hotel                    |
| Tue 12 Jan to Fri 15 Jan, 3 nights, 2 guests |
| [Folio]                                      |
| [View my bookings]                           |
```

The page shows only what the server says for this booking, whatever the URL claims.

| State | Heading | Text and action |
|---|---|---|
| Checking | Checking your payment | "This usually takes a few seconds." Re-check every 3 s for 30 s |
| Confirmed | Your room is booked | View my bookings |
| Still pending, hold live | We haven't received your payment yet | "If you paid, you don't need to pay again. Your room is held until {time}." Check again, View my bookings |
| Not completed (cancelled or lapsed) | Payment not completed | "You haven't been charged, and the room is no longer held." Back to room |
| Late, refunding | The room was taken before your payment arrived | "We're refunding {total} to your card." |
| Late, refunded | Same | "We've refunded {total}. Your bank may take a few days to show it." |
| Late, refund failed | Same | "The refund is delayed. The hotel can see this and will retry." |
| Not found / not yours | Booking not found | View my bookings |
| Error | We couldn't check your booking | "Don't pay again. Try again or look in My bookings." with reference |

Use "You haven't been charged" only when the server reports no payment; otherwise use the pending text. Result headings are announced once (`role="status"`); focus on `h1`.

Fields: bookingId, reference, status, refundState, paymentReceived, holdExpiresAt, hotelName, roomName, roomId, checkIn, checkOut, guests, folio fields.

### G5 My bookings (S5) - S1-01 to 03, RF-01, RF-02, TX-01

```
DESKTOP                                                       MOBILE
| My bookings                                                || My bookings          |
| [img] Sea View 2, Harbour Hotel   [Confirmed]    397.65 USD|| Sea View 2           |
|       12-15 Jan 2027, 2 guests    361.50 + tax 36.15       || [Confirmed]          |
|       Cancel free until 10 Jan             [Cancel booking]|| dates, folio compact |
|------------------------------------------------------------|| [Cancel booking]     |
```

One list, newest first; paged by 20. Actions by state: Awaiting payment "Resume payment" (to room with dates) and "Held until {time}"; Confirmed "Cancel booking" or "Online cancellation closed on {date}. Contact the hotel."; Completed "Write a review" or "You reviewed this stay (4 of 5)"; refund badges as 4.3, plus "Refresh" while pending. Missing guest count (migrated) is omitted.

States: skeleton; empty "You have no bookings yet." [Find a room]; error; session ended.

Cancel dialog: title "Cancel this booking?"; body "Sea View 2, 12-15 Jan 2027. We'll refund 397.65 USD to your card."; buttons "Keep booking" (focused), "Cancel booking" (danger). Success: "Booking cancelled. Your refund is in progress."

Fields: bookings[bookingId, reference, hotelName, roomName, roomId, imageUrl, checkIn, checkOut, guests, nightlyRate, subtotal, taxPercent, tax, total, status, refundState, holdExpiresAt, canCancel, cancelByDate, cancelBlockedReason, canReview, reviewStars, createdAt], page, totalCount.

### G6 Write a review (S6) - RV-01, RV-02

```
BOTH (max 36rem)
| Review your stay                 |
| Sea View 2, 12-15 Jan 2027       |
| Your rating  * * * * *           |
| Your review [textarea]           |
| 0 of 1000 characters             |
| Shown with your first name.      |
| [Post review]   Cancel           |
```

Errors: "Choose a rating from 1 to 5 stars." / "Write your review, up to 1000 characters." Counter is announced only near the limit (last 100). Text renders as plain text. Success: "Review posted." Refused: "You've already reviewed this stay." or "You can review after check-out." Fields: bookingId, roomName, checkIn, checkOut, canReview; sends stars, text.

### G7 Room reviews, public (S6) - RV-03

Heading "Reviews of {roomName}", `RatingDisplay`, then list (first name, stars, date, text), paged by 10. Single column at all widths. Empty "No reviews yet." Not found as G3. This exists because visitors may read reviews but not open room details. Fields: roomName, averageRating, reviewCount, reviews[], page.

### G8 Profile (S2; also admin A8) - S3-01

```
BOTH (max 36rem)
| Profile                                        |
| Name    Jo Bloggs        (from your account)   |
| Email   jo@example.com   (from your account)   |
| Phone (optional) [          ]                  |
| [Save phone]                                   |
| Manage password and account (opens {provider}) |
```

Name and email are a definition list, not disabled inputs. States: loading, save busy, "Phone number saved.", invalid phone, error. Account link opens in a new tab with the external icon and hidden text "(opens in a new tab)"; hidden if no account URL. Fields: name, email, phone, providerName, accountUrl.

### G9 Sign-in states (S2) - ID-01, ID-02, ID-06, ID-08, S3-04, M2-03, M5-06

All are one centred panel, identical on mobile and desktop.

```
| Sign in                                  |
| [Continue with {provider 1}]             |
| [Continue with {provider 2}]             |
```

Chooser appears only with two or more providers, equal-weight buttons, names from configuration. Register uses the same chooser with heading "Create an account". No configured provider: "Sign-in isn't set up."

| Case | Heading and text | Actions |
|---|---|---|
| Returning | "Signing you in..." | - |
| Failed or cancelled | "Sign-in didn't finish. Nothing was changed." | Try again, Go home |
| Provider unreachable | "Sign-in is unavailable right now. You can still browse rooms. Try again in a few minutes." | Try again, Browse rooms |
| Session ended | "Your session ended. Sign in again to continue." (warning banner over current page; protected content removed) | Sign in |
| Access denied | "You don't have access to this page." Admin site: "This account can't use the admin site. Ask an administrator for access." | Go home, Sign out |
| Email unverified | "We couldn't connect your earlier bookings. Your email address isn't verified with {provider}. Ask the hotel to verify it, then sign in again." | Sign out, Browse rooms |
| Already linked | "We couldn't connect your earlier bookings. That account is linked to a different sign-in. Sign in the way you did before, or ask the hotel for help." | Sign out, Browse rooms |

Never promise an email. Do not show account-bound screens in the last two cases. Fields: providers[key, displayName]; linkStatus (ok, emailUnverified, linkedElsewhere); roles[].

### G10 Keycloak theme (optional, not required by any criterion)

Extend `keycloak.v2` login theme with CSS only: paper background, `--primary` buttons, the two fonts, realm display name "Hotel Reservations", no template overrides, keep Keycloak's labels and focus behaviour. The theme files would live with the realm in the Infrastructure repository. Default: skip.

## 8. Admin screens

Signed-out landing (S2): panel "Hotel Admin", button "Sign in". No Register: admin roles are granted in the provider.

### A1 Dashboard (S6) - DB-01, DB-02, EM-03

```
DESKTOP                                                   MOBILE
| Dashboard   Hotel[All v] From[ ] To[ ] [Show]          || Dashboard          |
| (banner: Email is off. Bookings still work.)           || > Hotel and period |
| Occupancy        Room revenue       Tax                || Occupancy 15%      |
| 15%              300.00 USD         30.00 USD          || [meter]            |
| [==--------]     before tax         collected          || Revenue 300.00 USD |
| 3 of 20 room-nights                                    || Tax 30.00 USD      |
| By hotel: table with an occupancy bar per row          || hotel blocks       |
```

Tablet: three figures in a row, table below. Default: all hotels, current month, From and To inclusive. One panel divided by rules, not three floating cards. The by-hotel table appears only for "All" with two or more hotels. States: skeleton; zeros with "No bookings in this period."; "No active rooms, so occupancy is 0%."; To before From: field error; load error. Email banner: off ("Email is off. Bookings still work. Add mail settings to send messages.") or failing ("{n} booking emails failed." View bookings).

Fields: occupancyPercent, bookedRoomNights, availableRoomNights, revenue, tax, byHotel[hotelName, occupancyPercent, bookedRoomNights, availableRoomNights, revenue, tax], emailEnabled, emailFailedCount.

### A2 Rooms (S3) - M5-09, M5-12, M5-13, M3-06, AM-02

```
DESKTOP                                                             MOBILE
| Rooms                                              [New room]    || Rooms  [New room]   |
| Hotel[All v] Status[All v]                                       || > Filters           |
| Photo Name    Hotel    Type   Guests Rate   Status   Actions     || [ph] Sea View 2     |
| [ ]   Sea 2   Harbour  Double 2      120.50 Active   Edit        || Harbour, Double     |
|                                                  Deactivate Delete| 120.50, Active      |
                                                                    | Edit Deactivate Delete
```

Paged by 25, sort by name, hotel, rate. Status: Active, Inactive. No "Booked/Free". States: skeleton; "No rooms yet." [New room]; "No rooms match these filters."; error.
Dialogs: "Deactivate {name}? Guests won't see it. Existing bookings stay." / "Delete {name}? It leaves this list and guest search. Its bookings are kept." Buttons "Keep room", "Delete room". Reactivate needs no dialog.

Fields: rooms[id, imageUrl, name, hotelId, hotelName, typeName, amenities[], occupancy, nightlyRate, sizeSqFt, isActive, createdAt, createdBy, version], totalCount.

### A3 Room form (S3) - M5-09, M5-10, M5-11, M5-14, M5-15, HT-04, AM-02

```
DESKTOP (form max 48rem)                      MOBILE: same order, one column
| < Rooms    New room / Edit Sea View 2      |
| Hotel [v]            Name [            ]   |
| Type [v]             Guests [ ]            |
| Nightly rate USD [ ] Size sq ft [ ]        |
| Details [                              ]   |
| Amenities [] Wifi [] Balcony [] ...        |
| Photos   JPG or PNG, up to 5 MB each       |
| [Choose files]                             |
| [img Remove] [img Remove] [uploading 40%]  |
|------------------------------------------- |
| [Save room]  Cancel                        |
```

- Hotel is read-only for a room with bookings: "A room with bookings can't move to another hotel."
- Each file: uploading, done, or rejected ("menu.pdf: use a JPG or PNG." / "big.jpg is over 5 MB." / "photo.png isn't a valid image."). Others continue. Save disabled while uploading, with "Waiting for uploads".
- Remove is staged: tile dims, "Removed when you save", Undo. Cancel discards all changes; if changed, confirm "Discard changes?".
- Errors: "Enter a name." "A room with this name already exists in {hotel}." "Choose a hotel." "Choose a type." "Enter a rate above 0 with at most 2 decimals." "Enter a size above 0." "Enter at least 1 guest." "Enter details." "Add at least one photo."
- Conflict: dialog "This room changed while you were editing. Reload to see the latest version. Your changes weren't saved." "Reload room", "Stay here" (Save then stays disabled).
- No hotel or type exists: banner with link (Developer: "Ask an administrator to add one.").

Fields: id, hotelId, name, typeId, amenityIds[], occupancy, nightlyRate, sizeSqFt, details, images[id, url], hasBookings, version; upload result[id, url] or error code.

### A4 Hotels (S3) - HT-01, HT-02, HT-04

```
DESKTOP                                                        MOBILE
| Hotels                                        [New hotel]   || rows as blocks      |
| Name  Address  Time zone  Tax %  Cancel days  Rooms  Status  Edit
form:  Name, Address, Time zone [select], Tax %, Cancellation window (days), [x] Active, [Save hotel]
```

Form is its own page, one column. Hints: tax "0 to 100. Changes affect new bookings only."; window "0 to 365 days before check-in. Changes affect new bookings only." Defaults: tax 0, window 2, active. Errors: "Enter a name." "Another hotel has this name." "Choose a time zone." "Enter tax from 0 to 100." "Enter whole days from 0 to 365." Unticking Active confirms: "Deactivate {name}? Guests won't see its rooms. Bookings stay." Empty: "No hotels yet." No delete.

Fields: hotels[id, name, address, timeZone, taxPercent, cancellationWindowDays, isActive, roomCount, version]; timeZones[id, label].

### A5 Types and amenities (S3) - AM-01

```
DESKTOP (two columns)                  MOBILE (stacked)
| Room types            | Amenities         |
| [new name] [Add type] | [new name] [Add]  |
| Standard  4 rooms  Rename Delete | ...    |
```

Rename edits in the row (input, Save, Cancel; Esc cancels, focus returns). Delete confirms. In use: Delete stays enabled and explains: "Standard is used by 4 rooms. Change those rooms first." Errors: "Enter a name." "That name already exists." Empty: "No amenities yet. Add one above." Fields: types[id, name, roomCount], amenities[id, name, roomCount].

### A6 Bookings (S5) - S2-01, S2-02, S2-04, RF-01 to 03, EM-03, M4-08, TX-01, HT-03

```
DESKTOP LIST
| Bookings   Hotel[All v] Status[All v]  [Apply]                                        |
| Ref   Guest   Hotel / room     Dates        Subtotal  Tax   Total  Status     Refund  |
| 1042  J Bloggs Harbour/Sea 2   12-15 Jan    361.50    36.15 397.65 Confirmed  -       |
| 1031  ...                                                          Expired    Failed  |
|        ! Needs review: overlaps booking 1029                                          |
DESKTOP DETAIL
| < Bookings   Booking 1042  [Confirmed]              [Check in] [Cancel and refund]    |
| Guest name, email, phone      |  Folio                                                |
| Hotel, room, dates, guests    |  Payment and refund references, refund reason         |
| Cancellation window           |  Email: Sent / Off / Failed                           |
| History: status, time, who                                                            |
MOBILE: list rows as blocks (ref, guest, dates, total, badges); detail one column, actions under heading
```

Tablet list hides subtotal and tax behind the detail link; Total stays. Paged by 25, newest first. Ref is the link.

Actions: Check in and Check out show for Confirmed and Checked-in respectively; if not allowed now, button disabled with visible reason ("Check-in opens on 12 Jan, hotel time."). Cancel and refund for Confirmed only. Retry refund when refund failed. Refunded or pending: no refund action. No control sets paid or refunded.

Dialogs: "Check in J Bloggs to Sea View 2?" / "Check out J Bloggs?" / "Cancel booking 1042 and refund 397.65 USD? This can't be undone." / "Retry the 397.65 USD refund?". Conflict: "This booking changed. It's now {status}." then reload. Success: "Checked in." "Checked out." "Booking cancelled. Refund requested." "Refund retry started." Retry failure: "The refund failed again: {reason}".

States: skeleton; "No bookings yet."; "No bookings match these filters." [Clear filters]; not found; error. Migrated records show "Not recorded" for missing guests or rate.

Fields: list: bookings[id, reference, guestName, hotelName, roomName, checkIn, checkOut, subtotal, tax, total, status, refundState, needsReview, reviewNote], page, totalCount. Detail adds guestEmail, guestPhone, guests, nightlyRate, taxPercent, cancellationWindowDays, refundFailureReason, paymentReference, refundReference, emailOutcome, history[status, at, actor], canCheckIn, canCheckOut, canCancel, canRetryRefund, blockedReason, version.

### A7 Reviews (S6) - RV-03

```
DESKTOP                                                          MOBILE
| Reviews   Hotel[All v] Show[All v]                            || blocks:             |
| Date  Hotel/room  Guest  Stars  Review text  State    Action  || room, stars, text,  |
|                                              Visible  [Hide]  || state, [Hide]       |
```

Text wraps in full. Hidden rows show "Hidden" badge and "Restore". No dialog (reversible); success "Review hidden. It no longer counts in the rating." Empty, filtered-empty, error. Paged by 25. Fields: reviews[id, date, hotelName, roomName, firstName, stars, text, isHidden].

## 9. Accessibility notes by screen

All screens: landmarks (header, nav, main, footer), one h1, DOM order equals visual order, focus per 4.1, 200% zoom and 320px reflow.

| Screen | Specific checks |
|---|---|
| G1, G2 | Search is `role="search"`; result count announced; each "View room" includes the room name; filters reachable before results |
| G3 | DOM order at all widths: heading, gallery, booking form, description, amenities, reviews; desktop puts the form in the right column with grid areas; price changes polite, errors assertive |
| G4 | Polling announces only on state change; "Check again" always keyboard reachable after timeout |
| G5 | Each booking is an `li` with an h2; actions name room and date; after cancel, focus the card heading |
| G6 | Radio group and textarea errors in summary |
| G8, G9 | Plain headings and buttons; session banner is `role="alert"` |
| A1 | Meter has text value; table mirrors bars |
| A2, A4, A5, A6, A7 | 4.4 tables; filter changes announce result count; after a row is deleted focus the table caption |
| A3 | Upload progress and rejections announced politely; Remove and Undo names include photo number |

Keyboard path to verify (UX-02): home, search, filters, view room, dates, pay button, Stripe; and rooms, new room, all fields, file chooser, remove, save.

## 10. Coverage

| Screen | Slice | Screen | Slice |
|---|---|---|---|
| Shells, app states, tokens, G1 look | 1 | G5, A6 | 5 |
| G8/A8, G9, admin landing | 2 | G4 refund states | 5 |
| G2 filters, G3 info, A2-A5 | 3 | G6, G7, G3 reviews, A1, A7 | 6 |
| G1-G4 booking | 4 | | |

In slice 1, existing screens get tokens and shell only; existing login pages stay until slice 2.

Not designed here: M5-16 (generated API reference page), ID-09 password and lockout screens (Keycloak's own).

## 11. Assumptions

- Guest name and email on a booking come from the account and are not editable.
- A booking has a short human-readable `reference`; if the API has none, show the id.
- Room size is in square feet, as today.
- Unlinkable accounts can browse but not use account-bound screens.
- English only; no dark theme.
