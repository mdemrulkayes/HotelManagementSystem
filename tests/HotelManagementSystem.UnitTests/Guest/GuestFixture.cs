using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Blazored.LocalStorage;
using Bunit;
using Common.Contracts.Accounts;
using HotelManagementSystem.BlazorWasm.Auth;
using HotelManagementSystem.BlazorWasm.Core;
using HotelManagementSystem.BlazorWasm.Service;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace HotelManagementSystem.UnitTests.Guest;

/// <summary>A bUnit context wired like the guest site, with the network and local storage faked.</summary>
public abstract class GuestContext : BunitContext
{
    internal FakeApi Api { get; } = new();
    internal MemoryStorage Storage { get; } = new();

    protected GuestContext()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var client = new HttpClient(Api) { BaseAddress = new Uri("http://api.test/api/") };
        Services.AddSingleton(client);
        Services.AddSingleton<TimeProvider>(new FixedClock());
        Services.AddSingleton<ApiSettings>(new ApiSettings(client.BaseAddress));
        Services.AddSingleton<ILocalStorageService>(Storage);
        Services.AddScoped<ApiClient>();
        Services.AddSingleton<SessionMonitor>();
        Services.AddSingleton<AuthenticationStateProvider>(Auth);
        Services.AddSingleton<ProviderProbe>(Probe);
        Services.AddScoped(_ => SignInSetup);
        Services.AddScoped<GuestAccount>();
        Services.AddScoped(services => new SignInService(SignInSetup,
            services.GetRequiredService<NavigationManager>(), JSInterop.JSRuntime));
        Services.AddScoped<ICatalogService, CatalogService>();
        Services.AddScoped<IBookingService, BookingService>();
        Services.AddScoped<IReviewService, ReviewService>();
        // Quick checks, so that a test sees the whole waiting time of the booking page in milliseconds.
        Services.AddSingleton(new BookingPolling(TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(15)));
    }

    internal FakeAuthState Auth { get; } = new();
    internal FakeProbe Probe { get; } = new();

    /// <summary>One provider that offers registration; set before the first render for another setup.</summary>
    internal GuestSignInConfig SignInSetup { get; set; } = Setup(Provider("hotel", "Hotel ID"));

    internal static AuthProviderInfo Provider(string key, string name, bool registration = true) =>
        new(key, name, $"https://{key}.test", "hms-guest", ["openid"], registration);

    internal static GuestSignInConfig Setup(params AuthProviderInfo[] providers) =>
        new(new PublicConfig(providers), providers.FirstOrDefault());

    internal static Me Person(LinkStatus status = LinkStatus.Ok, string? phone = null, params string[] roles) =>
        new("Ann Guest", "ann@example.test", phone, status != LinkStatus.Ok ? [] : roles is [] ? ["User"] : roles,
            status, "hotel", "Hotel ID", "https://hotel.test/account");

    protected async Task<GuestAccount> SignInAsync(Me? me = null)
    {
        Api.On("GET /api/me", HttpStatusCode.OK, me ?? Person());
        Auth.SignIn();
        var account = Services.GetRequiredService<GuestAccount>();
        await account.Initialize();
        await account.WhenLoaded();
        return account;
    }
}

internal sealed class FakeAuthState : AuthenticationStateProvider
{
    private ClaimsPrincipal _user = new(new ClaimsIdentity());

    public Exception? Failure { get; set; }

    public override Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        if (Failure is not { } failure)
            return Task.FromResult(new AuthenticationState(_user));

        Failure = null;
        return Task.FromException<AuthenticationState>(failure);
    }

    public void SignIn() => _user = new ClaimsPrincipal(new ClaimsIdentity(
        [new Claim("sub", "s1"), new Claim("name", "Ann Guest")], "test"));
}

internal sealed class FakeProbe() : ProviderProbe(new HttpClient())
{
    public bool Reachable { get; set; } = true;

    public override Task<bool> IsReachableAsync(string authority) => Task.FromResult(Reachable);
}

internal sealed class FixedClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2027, 1, 12, 10, 0, 0, TimeSpan.Zero);
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

/// <summary>Answers by "METHOD path"; an unknown route is a test mistake and looks like a network failure.</summary>
internal sealed class FakeApi : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> _routes = new(StringComparer.OrdinalIgnoreCase);

    public List<(string Route, string? Token, string Body)> Calls { get; } = [];

    /// <summary>Path and query of every call, for what the route key leaves out.</summary>
    public List<string> Addresses { get; } = [];

    public void On(string route, HttpStatusCode status, object? body) => _routes[route] = () => Respond(status, body);

    /// <summary>One answer after the other, the last one for every call after that.</summary>
    public void OnSequence(string route, params (HttpStatusCode Status, object? Body)[] answers)
    {
        var next = 0;
        _routes[route] = () =>
        {
            var answer = answers[Math.Min(Interlocked.Increment(ref next) - 1, answers.Length - 1)];
            return Respond(answer.Status, answer.Body);
        };
    }

    /// <summary>Holds the answer of a route until the returned source is completed.</summary>
    public TaskCompletionSource Hold(string route)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _gates[route] = gate;
        return gate;
    }

    public int CallCount(string route) => Calls.Count(c => string.Equals(c.Route, route, StringComparison.OrdinalIgnoreCase));

    private readonly Dictionary<string, TaskCompletionSource> _gates = new(StringComparer.OrdinalIgnoreCase);

    public void Fail(string route) => _routes[route] = () => throw new HttpRequestException("secret socket detail");

    public static HttpResponseMessage Respond(HttpStatusCode status, object? body) => new(status)
    {
        Content = new StringContent(
            body as string ?? JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json")
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var route = $"{request.Method} {request.RequestUri!.AbsolutePath}";
        var sent = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Addresses.Add(request.RequestUri.PathAndQuery);
        Calls.Add((route, request.Headers.Authorization?.Parameter, sent));

        if (_gates.TryGetValue(route, out var gate))
            await gate.Task.WaitAsync(cancellationToken);

        return _routes.TryGetValue(route, out var answer)
            ? answer()
            : throw new HttpRequestException($"No fake for {route}");
    }
}

internal sealed class MemoryStorage : ILocalStorageService
{
    private readonly Dictionary<string, string> _items = [];

#pragma warning disable CS0067 // Never raised: nothing here listens.
    public event EventHandler<ChangingEventArgs>? Changing;
    public event EventHandler<ChangedEventArgs>? Changed;
#pragma warning restore CS0067

    public ValueTask SetItemAsync<T>(string key, T data, CancellationToken cancellationToken = default)
    {
        _items[key] = JsonSerializer.Serialize(data);
        return ValueTask.CompletedTask;
    }

    public ValueTask<T?> GetItemAsync<T>(string key, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(_items.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json) : default);

    public ValueTask SetItemAsStringAsync(string key, string data, CancellationToken cancellationToken = default)
    {
        _items[key] = data;
        return ValueTask.CompletedTask;
    }

    public ValueTask<string?> GetItemAsStringAsync(string key, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(_items.GetValueOrDefault(key));

    public ValueTask RemoveItemAsync(string key, CancellationToken cancellationToken = default)
    {
        _items.Remove(key);
        return ValueTask.CompletedTask;
    }

    public async ValueTask RemoveItemsAsync(IEnumerable<string> keys, CancellationToken cancellationToken = default)
    {
        foreach (var key in keys) await RemoveItemAsync(key, cancellationToken);
    }

    public ValueTask ClearAsync(CancellationToken cancellationToken = default)
    {
        _items.Clear();
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> ContainKeyAsync(string key, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(_items.ContainsKey(key));

    public ValueTask<string?> KeyAsync(int index, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(_items.Keys.ElementAtOrDefault(index));

    public ValueTask<IEnumerable<string>> KeysAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IEnumerable<string>>(_items.Keys);

    public ValueTask<int> LengthAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(_items.Count);
}
