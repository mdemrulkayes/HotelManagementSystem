# Architecture style: layered, vertical slice or Clean Architecture

Date: 2026-12-23. **Status: approved by the user on 2026-12-23**, including ArchUnitNET. It is applied in [architecture.md](architecture.md) (section 2.2 and D15), which is the source of truth where the two differ. This opinion is based on reading the code and documents; nothing was built or run. Delivery slice 1 was still being finished at the time.

Terms: a **delivery slice** is one of the six stages of work. A **use case** is one operation in code, such as "create booking"; this is what vertical slice architecture (VSA) calls a slice.

## 1. Decision

**Use a mix: vertical slices inside `Business`, and keep the approved projects.**

- Each guest operation, and each booking or payment action, becomes one class in one file under its feature folder.
- Simple admin screens (hotels, types, rooms, reviews, dashboard) keep the one service per feature already designed.
- Booking and payment rules stay shared, in one place.
- No mediator library, no new projects, no project merges.
- Agree it before delivery slice 2 and apply it as slices 2 to 6 are written. Do not convert the old code.

This is a small amendment. The approved design already groups `Business` by feature, which is most of the benefit of VSA. What remains is splitting the large services by operation and adding a test that protects the boundaries.

## 2. Is the premise right?

| Statement | View |
|---|---|
| "It is a classic layered application" | Right for the old code: controller, repository, EF Core. But there is no real business layer. `AccountController` holds about 460 lines of logic, the duplicate-name rule sits in an admin page (`CreateEditBase.cs`), and the repositories mostly wrap `SaveChanges` |
| "It can move easily to VSA" | Right, but mainly because the old code is being replaced. `Business/Core` and `Business/Persistence` are about 300 lines, and slices 2 to 4 already delete them. Converting them first would be wasted work |
| "So it should be VSA" | Half right. VSA suits independent operations, and most of this application is that. Booking and payment are the opposite: several operations must obey the same rules exactly |

## 3. Comparison

| Concern | (a) Approved design | (b) Strict VSA | (c) Clean Architecture | Mix |
|---|---|---|---|---|
| Two hosts sharing use cases | Good: both call `Business` | Weak: a slice is built around one endpoint, but admin operations have none. Endpoint code would load into the admin host, or the admin site would need the API | Good | Good: endpoint and Razor page are both thin callers |
| Shared rules: room lock, availability, payment check, refunds | Good: one helper, one confirmation path | Risky: "each slice owns its logic" invites a second copy of a rule that must exist once | Good | Good: rules shared on purpose, and tested |
| Finding and changing one operation | Fair: `BookingService` would hold several long operations | Best | Poor: one change crosses four projects | Good: one file, plus the endpoint |
| Workers | Good | Fair | Good | Good: workers call the same use-case classes |
| Browser contracts without server packages | Good: `Common` | Needs a separate contracts project anyway | Good | Good: unchanged |
| Parallel work, one owner per file | Fair: big service files | Good | Fair: shared layers | Good |
| Testing | Good | Good | Best for rules without a database, but the hard risks here are SQL locks, which need a real database | Good |
| Cost and risk now | None | High: projects, Dockerfiles, CI and tests change just after they were stabilised | High: new projects, repository interfaces and mapping | Low |

**Why not strict VSA.** Confirming a payment has four callers (webhook, return page, abandon, worker), and every confirmation, expiry and room move takes the same room lock (6.2, 6.4). A copy that drifts means a double booking or a wrong refund. Putting endpoints beside handlers is also worth little when half the use cases are called from Razor pages.

**Why not Clean Architecture.** Its useful parts are already in the design: pure rules (`BookingRules`), and interfaces around Stripe and email. The rest would hide EF Core behind interfaces, yet correctness depends on a specific SQL lock and on what is read after it. There is one database and no plan to change it, so the extra layers would add code without reducing a known risk.

**Strongest argument against the mix.** The approved design is adequate, already reviewed, and could be built unchanged. The mix gives two shapes (use-case classes and admin services) where one would be more uniform. I still prefer it because checkout, payment and refund are the longest and riskiest operations, and they are easier to write, review and test one file at a time. If you want no change at all, (a) is a sound second choice. (b) and (c) are not worth their cost here.

## 4. What it looks like

### 4.1 Projects

No project is added, merged, renamed or removed compared with section 2.

| Project | Change from section 2 |
|---|---|
| `Common`, `DataAccess`, `HotelManagementSystem.BlazorWasm`, `HotelManagementSystem.Components` | None. Browser contracts stay in `Common`; entities, `CoreDbContext` and migrations stay in `DataAccess` |
| `Business` | Use-case classes inside the planned feature folders. `Core/` and `Persistence/` disappear during slices 2 to 4, as already planned |
| `HotelManagementSystem.Api` | Controllers stay, and call use cases directly |
| `HotelManagementSystem.BlazorServer` | None. Pages keep calling the interfaces of section 5.5 |
| `tests/HotelManagementSystem.UnitTests` | New `Architecture/` folder and one package |

### 4.2 Worked example: create booking (E9)

```
Common/Contracts/Bookings/
  CheckoutRequest.cs, CheckoutResult.cs       request and response, shared with the browser
Business/
  Bookings/
    CreateBooking.cs                          validation, room lock, insert or resume, result
    CheckoutSession.cs                        helper: Stripe session outcomes (table in 6.3)
    GetQuote.cs                               E7
    GetBooking.cs                             E11, with its projection to BookingResult
    ListMyBookings.cs  CancelBooking.cs       E10; E14 and admin cancel
    CheckInBooking.cs  CheckOutBooking.cs  RetryRefund.cs
    BookingAdminService.cs                    IBookingAdminService: admin list and detail, calls the classes above
    BookingsRegistration.cs                   AddBookings()
  Payments/
    IPaymentGateway.cs  ProcessSession.cs  CheckPayment.cs  AbandonCheckout.cs  ProcessRefund.cs
    PaymentsRegistration.cs                   AddPayments()
  Shared/
    Actor.cs  AppException.cs  RoomLock.cs  HotelClock.cs  BookingRules.cs
HotelManagementSystem.Api/
  Controllers/BookingsController.cs           E9, E10, E11, E14: one line each
  Controllers/PaymentsController.cs           E12, E13, E16
  Infrastructure/{Payments,Workers}/          Stripe and fake gateways; timers that call the use cases
tests/
  HotelManagementSystem.UnitTests/Business/Bookings/          rules and validation
  HotelManagementSystem.IntegrationTests/Bookings/CreateBookingTests.cs    API, SQL Server, races
```

```csharp
public sealed class CreateBooking(IDbContextFactory<CoreDbContext> db, RoomLock rooms, CheckoutSession sessions)
{
    public Task<CheckoutResult> HandleAsync(Actor actor, CheckoutRequest request, CancellationToken ct);
}

[HttpPost]
public async Task<ActionResult<CheckoutResult>> Create(CheckoutRequest request, CreateBooking useCase, CancellationToken ct);
```

### 4.3 Rules

**Style**

- A use case is a plain class with one public `HandleAsync`, which takes the `Actor` and checks the role itself. No interface, base class or marker type.
- Validation is in the use case, because most of it needs the hotel's date or the room. Mapping is an EF Core projection beside the query. Neither needs a library.
- Keep a separate file for each guest operation and each action that changes a booking or payment. Admin screens that only list and edit data stay one service per feature.
- The admin interfaces of section 5.5 stay exactly as approved. Admin page tests use fakes of them, and admin pages can be built before the services. The cost is a few forwarding lines in `BookingAdminService`.
- Tests stay in the test projects, in matching folders, so production projects carry no test packages.

**Dependencies**

| Code | May use |
|---|---|
| Any feature | `Business/Shared`, `Common`, `DataAccess`. It may read any table by projection |
| `Bookings` | also `Payments`, only `IPaymentGateway` and its result types; and `Images`, only `IImageStore` |
| `Rooms` | also `Images`, only `IImageStore` |
| All other pairs of features | Nothing from each other. `Payments` never uses `Bookings` |
| Hosts | Use cases, section 5.5 interfaces, `AddXxx()` methods. Workers open a service scope per batch |

- E12 and E13 return a `BookingResult`: the controller runs the payment use case, then `GetBooking`. This avoids a circular dependency between `Payments` and `Bookings`.
- `Shared` accepts only rules needed by two or more features. Availability, price, permitted actions and status changes exist only in `BookingRules`. Every status change goes through it, so the check and the history row cannot be forgotten.

**Enforcement**

- Project references already stop the browser reaching `Business`, and `Business` reaching Stripe.
- A new architecture test checks the table above, that only `BookingRules` sets a booking's status, and that only `RoomLock` starts a locked transaction. Setup code in `DataAccess` is exempt.
- Proposed package: [TngTech.ArchUnitNET](https://www.nuget.org/packages/TngTech.ArchUnitNET) 0.13.5, Apache-2.0, October 2026, in the unit test project only. It brings Newtonsoft.Json into that test project. **[verify]** that it reads .NET 11 assemblies. If not, a short test that scans `Business` source files for references between features is enough.

### 4.4 Mediator, minimal APIs

| Option | Finding | Choice |
|---|---|---|
| MediatR | Now [RPL-1.5 or a commercial licence](https://raw.githubusercontent.com/LuckyPennySoftware/MediatR/main/LICENSE.md). The [free community licence](https://mediatr.io/) needs under USD 5 million revenue and yearly renewal | No |
| Wolverine | [MIT](https://github.com/JasperFx/wolverine), but far larger than the need | No |
| Mediator (source generator) | Active, [3.0.2](https://www.nuget.org/packages/Mediator.Abstractions); licence not confirmed | No |
| Plain classes from dependency injection | No licence, direct navigation, clear stack traces. No pipeline is needed: errors, logging and authentication are already in the hosts | **Yes** |

Keep **controllers**. Minimal APIs would work, but they handle binding errors and JSON options differently, so the approved error format would need to be proven again. They mainly help when an endpoint sits beside its handler, which section 3 rejects.

## 5. When, and what is redone

1. **Now:** finish delivery slice 1 as planned. Nothing in it is redone.
2. **Before slice 2:** after approval, amend `architecture.md` (section 6 below). Add the architecture test and its package as the first task of slice 2.
3. **Slices 2 to 6:** write new code in this style. Old repositories, controllers and their tests go when the plan already replaces them.

Converting before slice 2 would disturb the tests now being written against `IHotelRepository`, for code that slices 2 to 4 delete. Converting after slice 6 would mean rewriting and retesting finished payment code.

**Owners (12.1).** The roles and default areas stay. Three lines are clarified:

- PLT owns `Api/Controllers/PaymentsController.cs`, as it already owns E12, E13 and E16.
- API owns `Business/Shared/**`. In slice 4, `BookingRules` and `IPaymentGateway` are written first; then API and PLT work in parallel.
- API owns `UnitTests/Architecture/**`. PLT adds the package.

If more speed is needed, API work can be split between two engineers by feature folder.

## 6. Effect on approved decisions

| Item | Effect |
|---|---|
| D1 to D14 | All stand. D2 (admin in process) and D3 (keep the projects) are the main reasons for this choice |
| New D15 | Use-case classes in `Business`, shared booking rules, plain classes, controllers kept |
| Section 2 | Add the rules of 4.3; add ArchUnitNET to 2.1 |
| Section 5.5, last bullet | `IRoomSearchService`, `IBookingService`, `IReviewService` and `IPaymentService` are replaced by use-case classes. `IAccountService` and all admin interfaces stay |
| Section 6.4 | `PaymentService.ProcessSessionAsync` becomes `ProcessSession.HandleAsync`; still the only code that confirms a booking |
| Section 12 | The owner clarifications above, one small task in slice 2 |
| Endpoints, contracts, data model, migrations, security, visible behaviour, Docker | **No change** |

## 7. Effort and risks

| Option | Extra effort compared with the current plan |
|---|---|
| Mix | Small: a document amendment, one package and one test class. Slices 2 to 6 need about the same code, divided differently |
| Strict VSA | Medium to large: merge or rewire projects, then update Dockerfiles, CI and existing tests, before any feature work |
| Clean Architecture | Large: new projects, interfaces over data access and more mapping in every remaining slice |

| Risk | Response |
|---|---|
| A rule is copied into a use case | Architecture test, shared `BookingRules`, and the concurrency tests of section 10 |
| `Shared` becomes a dumping ground | The entry rule in 4.3, checked in review |
| Two shapes confuse contributors | One written criterion: guest operation or booking/payment change means its own file |
| The architecture library does not support .NET 11 yet | The source scan in 4.3 |

**When to reconsider.** Choose endpoint-per-slice if the admin site ever moves to the API. Consider separate modules or Clean Architecture if a second database, a second payment provider with different rules, or independent teams appear. None is in the requirements.

## 8. Questions for the user

1. Approve the mix, or keep the approved design unchanged? Recommended: the mix.
2. Is a test-only package (ArchUnitNET, Apache-2.0) acceptable? Recommended: yes. Otherwise the source scan is used.
