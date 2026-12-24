using System.Security.Claims;
using Business.Accounts;
using Business.Shared;
using Common.Contracts.Accounts;
using Business.Catalog;
using Business.Images;
using Business.Rooms;
using Common.Contracts.Catalog;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;
using Microsoft.AspNetCore.Components.Authorization;

namespace HotelManagementSystem.UnitTests.Admin;

/// <summary>The identity of the circuit, as the sign-in of the real site would build it.</summary>
internal sealed class FakeState : AuthenticationStateProvider
{
    private ClaimsPrincipal _user = Principal(AppRoles.Admin);

    public static ClaimsPrincipal Anonymous => new(new ClaimsIdentity());

    public static ClaimsPrincipal Principal(string role, LinkStatus status = LinkStatus.Ok) =>
        AccountClaims.Apply(new ClaimsPrincipal(new ClaimsIdentity([], "test")), new AccountResolution("test", status,
            status == LinkStatus.Ok ? new Actor("user-1", "Ada Admin", new HashSet<string> { role }) : null,
            "Ada Admin", "ada@example.test"));

    public void SignIn(ClaimsPrincipal user)
    {
        _user = user;
        NotifyAuthenticationStateChanged(Task.FromResult(new AuthenticationState(user)));
    }

    public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(_user));
}

internal sealed class FakeAccounts : IAccountService
{
    public string? Phone { get; private set; }
    public string? AccountUrl { get; set; } = "https://provider.test/account";
    public Exception? Failure { get; set; }

    public Task<Me> GetAsync(AccountResolution account, CancellationToken ct) => Failure is null
        ? Task.FromResult(new Me(account.Name, account.Email, Phone, [], account.LinkStatus, account.ProviderKey,
            "Test Provider", AccountUrl))
        : throw Failure;

    public Task<Me> UpdatePhoneAsync(AccountResolution account, string? phone, CancellationToken ct)
    {
        if (phone == "abc")
            throw new AppException(ErrorCodes.ValidationFailed, "Use 5 to 32 digits, spaces or + - ( ) .");

        Phone = phone;
        return GetAsync(account, ct);
    }

    public Task<AccountResolution> ResolveAsync(string providerKey, ClaimsPrincipal principal, CancellationToken ct) =>
        throw new NotSupportedException();
}

/// <summary>Records who called and fails on request, so pages can be tested against the service contract only.</summary>
internal abstract class FakeService
{
    public Actor? LastActor { get; private set; }
    public Exception? Failure { get; set; }

    protected void Enter(Actor actor, params string[] roles)
    {
        LastActor = actor;
        actor.RequireRole(roles);
        if (Failure is not null) throw Failure;
    }
}

internal sealed class FakeRoomAdmin : FakeService, IRoomAdminService
{
    public List<RoomRow> Rows { get; } = [];
    public RoomEdit? Edit { get; set; }
    public Exception? SaveFailure { get; set; }
    public RoomListQuery? LastQuery { get; private set; }
    public (int? Id, RoomInput Input, string? Version)? Saved { get; private set; }
    public List<string> Calls { get; } = [];

    public Task<PagedResult<RoomRow>> ListAsync(Actor a, RoomListQuery q, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin, AppRoles.Developer);
        LastQuery = q;
        var rows = Rows.Where(r => (q.HotelId is null || r.HotelId == q.HotelId) && (q.IsActive is null || r.IsActive == q.IsActive));
        rows = (q.Sort, q.Descending) switch
        {
            (RoomSort.Rate, false) => rows.OrderBy(r => r.NightlyRate),
            (RoomSort.Rate, true) => rows.OrderByDescending(r => r.NightlyRate),
            (RoomSort.Hotel, _) => rows.OrderBy(r => r.HotelName),
            (_, true) => rows.OrderByDescending(r => r.Name),
            _ => rows.OrderBy(r => r.Name),
        };
        var all = rows.ToList();
        return Task.FromResult(new PagedResult<RoomRow>(all.Skip((q.Page - 1) * 25).Take(25).ToList(), q.Page, 25, all.Count));
    }

    public Task<RoomEdit> GetAsync(Actor a, int id, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin, AppRoles.Developer);
        return Task.FromResult(Edit is { } edit && edit.Id == id ? edit : throw new AppException(ErrorCodes.NotFound, "Room not found."));
    }

    public Task<int> SaveAsync(Actor a, int? id, RoomInput input, string? version, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin, AppRoles.Developer);
        Saved = (id, input, version);
        return SaveFailure is null ? Task.FromResult(id ?? 100) : throw SaveFailure;
    }

    public Task SetActiveAsync(Actor a, int id, bool active, string version, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin, AppRoles.Developer);
        Calls.Add($"{(active ? "activate" : "deactivate")} {id} {version}");
        return Task.CompletedTask;
    }

    public Task DeleteAsync(Actor a, int id, string version, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin, AppRoles.Developer);
        Calls.Add($"delete {id} {version}");
        Rows.RemoveAll(r => r.Id == id);
        return Task.CompletedTask;
    }

    public static RoomRow Row(int id, string name, int hotelId = 1, bool active = true, decimal rate = 120.5m) => new(id, null,
        name, hotelId, hotelId == 1 ? "Harbour" : "Hillside", "Double", ["Wifi"], 2, rate, 300, active,
        new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), "Ada", $"v{id}");

    public static RoomEdit Existing(bool hasBookings = false) => new(7, 1, "Sea View", 1, [2], 2, 120.5m, 300, "Bright",
        [new RoomImage("a.png", "http://img.test/images/a.png"), new RoomImage("b.png", "http://img.test/images/b.png")],
        hasBookings, "v7");
}

internal sealed class FakeHotelAdmin : FakeService, IHotelAdminService
{
    public List<HotelRow> Rows { get; } = [new(1, "Harbour", "1 Quay", "UTC", 10m, 2, true, 3, "h1")];
    public Exception? SaveFailure { get; set; }
    public (int? Id, HotelInput Input, string? Version)? Saved { get; private set; }

    public Task<IReadOnlyList<LookupItem>> ListOptionsAsync(Actor a, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin, AppRoles.Developer);
        return Task.FromResult<IReadOnlyList<LookupItem>>(Rows.Select(r => new LookupItem(r.Id, r.Name)).ToList());
    }

    public Task<IReadOnlyList<HotelRow>> ListAsync(Actor a, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin);
        return Task.FromResult<IReadOnlyList<HotelRow>>(Rows.ToList());
    }

    public Task<HotelRow> GetAsync(Actor a, int id, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin);
        return Task.FromResult(Rows.FirstOrDefault(r => r.Id == id) ?? throw new AppException(ErrorCodes.NotFound, "Hotel not found."));
    }

    public Task<HotelRow> SaveAsync(Actor a, int? id, HotelInput input, string? version, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin);
        Saved = (id, input, version);
        return SaveFailure is null ? Task.FromResult(Rows[0]) : throw SaveFailure;
    }

    public IReadOnlyList<TimeZoneOption> TimeZones() => [new("UTC", "UTC (UTC+00:00)"), new("Europe/Paris", "Europe/Paris (UTC+01:00)")];
}

internal sealed class FakeCatalogAdmin : FakeService, ICatalogAdminService
{
    public Dictionary<CatalogKind, List<CatalogRow>> Rows { get; } = new()
    {
        [CatalogKind.RoomType] = [new(1, "Double", 4), new(2, "Suite", 0)],
        [CatalogKind.Amenity] = [new(2, "Wifi", 1)],
    };
    public Exception? SaveFailure { get; set; }
    public List<string> Calls { get; } = [];

    public Task<IReadOnlyList<CatalogRow>> ListAsync(Actor a, CatalogKind kind, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin, AppRoles.Developer);
        return Task.FromResult<IReadOnlyList<CatalogRow>>(Rows[kind].ToList());
    }

    public Task<CatalogRow> SaveAsync(Actor a, CatalogKind kind, int? id, string name, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin);
        if (SaveFailure is not null) throw SaveFailure;
        Calls.Add($"save {kind} {id?.ToString() ?? "new"} {name.Trim()}");
        var list = Rows[kind];
        var row = new CatalogRow(id ?? 50, name.Trim(), id is null ? 0 : list.First(r => r.Id == id).RoomCount);
        list.RemoveAll(r => r.Id == row.Id);
        list.Add(row);
        return Task.FromResult(row);
    }

    public Task DeleteAsync(Actor a, CatalogKind kind, int id, CancellationToken ct)
    {
        Enter(a, AppRoles.Admin);
        Calls.Add($"delete {kind} {id}");
        Rows[kind].RemoveAll(r => r.Id == id);
        return Task.CompletedTask;
    }
}

internal sealed class FakeImageStore : IImageStore
{
    private int _next;
    public TaskCompletionSource? Gate { get; set; }
    public List<string> Saved { get; } = [];

    public async Task<ImageUploadResult> SaveAsync(Actor a, string originalName, long size, Stream content, CancellationToken ct)
    {
        a.RequireRole(AppRoles.Admin, AppRoles.Developer);
        if (Gate is not null) await Gate.Task;
        var extension = Path.GetExtension(originalName).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png")) return new(null, ImageError.WrongType);
        if (size > ImageStore.MaxBytes) return new(null, ImageError.TooLarge);
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, ct);
        if (copy.Length == 0 || copy.GetBuffer()[0] != 0x89) return new(null, ImageError.NotAnImage);
        var name = $"new{++_next}{extension}";
        Saved.Add(name);
        return new(new RoomImage(name, UrlFor(name)), null);
    }

    public Task DeleteUnusedAsync(TimeSpan olderThan, CancellationToken ct) => Task.CompletedTask;
    public string UrlFor(string fileName) => $"http://img.test/images/{fileName}";
    public bool Exists(string fileName) => true;
    public Task DeleteIfUnusedAsync(IReadOnlyCollection<string> fileNames, CancellationToken ct) => Task.CompletedTask;
}
