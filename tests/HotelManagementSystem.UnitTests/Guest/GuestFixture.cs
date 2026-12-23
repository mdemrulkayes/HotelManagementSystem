using System.Net;
using System.Text;
using System.Text.Json;
using Blazored.LocalStorage;
using Bunit;
using Common.Contracts.Accounts;
using HotelManagementSystem.BlazorWasm.Core;
using HotelManagementSystem.BlazorWasm.Service;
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
        Services.AddScoped<IAuthenticationService, AuthenticationService>();
        Services.AddScoped<IHotelRoomService, HotelRoomService>();
        Services.AddScoped<IStripePaymentService, StripePaymentService>();
    }

    protected async Task<IAuthenticationService> SignInAsync()
    {
        await Storage.SetItemAsync("UserDetails",
            new UserDTO { Id = "u1", Name = "Ann Guest", Email = "ann@example.test", Token = "token" });
        await Storage.SetItemAsync("IsLoggedIn", true);
        var authentication = Services.GetRequiredService<IAuthenticationService>();
        await authentication.Initialize();
        return authentication;
    }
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

    public void On(string route, HttpStatusCode status, object? body) => _routes[route] = () => Respond(status, body);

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
        Calls.Add((route, request.Headers.Authorization?.Parameter, sent));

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
