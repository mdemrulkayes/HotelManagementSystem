# Bug report

Tested on 2026-12-29 at commit 1ee2a2e, by two hand testers and one automation tester. No critical or high bugs were found.

| Suite | Total | Passed | Failed |
|---|---|---|---|
| Unit | 1079 | 1079 | 0 |
| Integration | 343 | 343 | 0 |
| Browser | 90 | 88 | 2 (Q3-01) |

**Not tested by hand:** the signed-in admin site (dashboard, catalogue, photos, booking actions, refund retry, review moderation), because the demo admin password was not available to the tester. Browser tests cover part of it. Also not run by hand: expiry after 30 minutes, late payment, refund failure, Stripe unreachable, real Google sign-in, 768 px, performance.

Guest site: http://localhost:5103. Admin site: http://localhost:5102.

| ID | Severity | Criterion | Preconditions and steps | Expected | Actual | State |
|---|---|---|---|---|---|---|
| Q1-01 | Medium | UX-03 | Signed out. Open `/authentication/login-callback?code=forged&state=forged`, wait 20 s | "Sign-in didn't finish." with Try again and Go home | "Signing you in..." for ever | Verified by a browser test on the running site |
| Q1-02 | Medium | ID-01 | Signed out. Open `/rooms/1/reviews`, click Sign in, press Back on the Keycloak page | The reviews page | Keycloak again, every time | Verified by a browser test on the running site |
| Q1-03 | Medium | M5-08, HT-02 | Search with hotel "Any", open a room, click Back to results | The same results | Search narrowed to the hotel of the room | Verified by hand on the running site; unit test added |
| Q3-01 | Medium | UX-02 | Admin `/bookings` and `/reviews` with a row, run axe | No violation | `aria-required-children`: focusable `caption` in a `role="table"` | Verified by a browser test on the running site |
| Q1-04 | Low | RV-02 | Open `/bookings/{id}/review` of a reviewed stay | "You've already reviewed this stay." | Empty form, refused only on submit | Verified by a browser test on the running site |
| Q1-05 | Low | UX-03 | Hold a room for 1 guest, return with the same dates and 2 guests, click Resume payment | The guest is told that the hold is for 1 guest | The old count is kept silently | Verified by hand on the running site; unit test added |
| Q1-06 | Low | UX-03 | Signed in, API unreachable, open `/bookings` | "We can't reach the hotel service" with Try again | "Sign-in is unavailable right now", no retry | Verified by hand on the running site; unit test added |
| Q1-07 | Low | M5-08 | API unreachable, open the home page | Check-in today, check-out tomorrow | Empty dates | Verified by hand on the running site; unit test added |
| Q1-08 | Low | M3-01 | Home page, check-in yesterday or 31 nights, search | Error at the field | Goes to `/rooms`, error with a technical reference | Verified by hand on the running site; unit test added |
| Q2-01 | Low | UX-03 | Room page with check-out equal to check-in | One message | Two different messages | Verified by hand on the running site; unit test added |
| Q2-02 | Low | UX-01 | Signed in, open `/rooms/1` | "Your stay" once | Heading and legend both show it | Verified by hand on the running site; unit test added |
| Q1-09 | Low | M6-02 | Open Garden Double | A plausible size | "24 sq ft" | Rejected: the demo data already has square feet; this local database was filled by an older version |

Open question to the owner: Stripe's payment page offers the guest's local currency first (adaptive pricing), while AS-8 says all prices are in USD.

After fix round 1: 1095 of 1095 unit, 343 of 343 integration and 94 of 94 browser tests pass. All 11 accepted bugs are fixed and verified on the running site.

## Security scan (2026-12-29, code read only)

No critical or high findings. Decide the two medium ones before the site is public; they do not matter for local use.

| ID | Severity | Finding | Proposed fix | State |
|---|---|---|---|---|
| S-01 | Medium | One account can hold any number of rooms for 30 minutes without paying, again and again (`CreateBooking`). The requirements record "no limit" (OQ-6) | At most 3 live holds per guest, and a rate limit on `POST /api/bookings` | Open, owner decides |
| S-02 | Medium | Every `check-payment` call of an unpaid booking asks Stripe. A loop can use up Stripe's rate limit, and a 429 makes other guests lose their hold | Rate limit per guest, a short pause per booking, and treat 429 as "try again" | Open, owner decides |
| S-03 | Low | Anonymous search and review pages have no rate limit | Rate limit per address at the proxy or API | Open |
