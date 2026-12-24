using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Blazored.LocalStorage;
using Common.Contracts.Accounts;
using HotelManagementSystem.BlazorWasm.Auth;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;

namespace HotelManagementSystem.BlazorWasm.Service;

/// <summary>
/// The person of this tab: the provider sign-in, and the account the API has for it (<c>GET /api/me</c>). Pages and
/// the shell read it and listen to <see cref="Changed"/>.
/// </summary>
public sealed class GuestAccount : IDisposable
{
    /// <summary>localStorage: seen by every tab.</summary>
    public const string SignOutMarkKey = "hms.signOut";

    /// <summary>sessionStorage: when this tab first saw its sign-in.</summary>
    public const string SignedInAtKey = "hms.signedInAt";

    /// <summary>sessionStorage: set on sign-out, shown once on the next page.</summary>
    public const string SignedOutNoticeKey = "hms.signedOut";

    private readonly AuthenticationStateProvider _state;
    private readonly SessionMonitor _session;
    private readonly ApiClient _api;
    private readonly GuestSignInConfig _setup;
    private readonly IJSRuntime _js;
    private readonly ILocalStorageService _storage;
    private readonly TimeProvider _clock;
    private ClaimsPrincipal? _principal;
    private Task _loading = Task.CompletedTask;

    public GuestAccount(AuthenticationStateProvider state, SessionMonitor session, ApiClient api,
        GuestSignInConfig setup, IJSRuntime js, ILocalStorageService storage, TimeProvider clock)
    {
        _state = state;
        _session = session;
        _api = api;
        _setup = setup;
        _js = js;
        _storage = storage;
        _clock = clock;
        _state.AuthenticationStateChanged += OnStateChanged;
        _session.Changed += OnSessionChanged;
    }

    public event Action? Changed;

    private string? Subject => _principal?.FindFirst("sub")?.Value;

    public bool SessionEnded => _session.HasEnded;

    public bool IsSignedIn => Subject is not null && !_session.HasEnded;

    /// <summary>Null while loading, for a visitor, and when it could not be read (<see cref="Error"/>).</summary>
    public Me? Me { get; private set; }

    public ApiException? Error { get; private set; }

    public bool IsLoading { get; private set; }

    public string DisplayName => Me?.Name ?? _principal?.FindFirst("name")?.Value
        ?? Me?.Email ?? _principal?.FindFirst("email")?.Value ?? "Account";

    /// <summary>Signed in, but the sign-in could not be connected to an account.</summary>
    public bool IsBlocked => IsSignedIn && Me is { LinkStatus: not LinkStatus.Ok };

    /// <summary>Reads the sign-in of the tab. The account is fetched in the background.</summary>
    public async Task Initialize()
    {
        // What the sign-in before this one kept, tokens included.
        await _storage.RemoveItemAsync("UserDetails");
        await _storage.RemoveItemAsync("IsLoggedIn");
        // What the old checkout kept: the booking now lives only on the server.
        await _storage.RemoveItemAsync("OrderDetails");
        await _storage.RemoveItemAsync("InitialRoomBookingInfo");
        await ApplyAsync(await ReadStateAsync());
    }

    /// <summary>Waits for the account fetch that is under way.</summary>
    public Task WhenLoaded() => _loading;

    public Task ReloadAsync() => _loading = LoadAsync();

    /// <summary>
    /// False when the person signed out in another tab or the session ran out. This tab's copy of the session is then
    /// dropped. Call before an action that must not happen after sign-out.
    /// </summary>
    public async Task<bool> EnsureSessionAsync()
    {
        if (!IsSignedIn)
            return false;

        var mark = await _storage.ReadAsync<SignOutMark>(SignOutMarkKey);
        if (mark is null || mark.Subject != Subject
            || !long.TryParse(await GetSessionItemAsync(SignedInAtKey), out var signedInAt) || mark.At < signedInAt)
            return true;

        await ForgetSessionAsync();
        _session.MarkEnded();
        return false;
    }

    /// <summary>Saves or clears the phone number.</summary>
    public async Task SavePhoneAsync(string? phone)
    {
        try
        {
            Me = await _api.PutAsync<Me>("me/phone", new UpdatePhoneRequest(phone));
        }
        catch (ApiException e) when (e.Status == HttpStatusCode.Unauthorized)
        {
            _session.MarkEnded();
            return;
        }

        Changed?.Invoke();
    }

    /// <summary>Tells the other tabs, then ends the app session and the provider session.</summary>
    public async Task SignOutAsync(SignInService signIn)
    {
        if (Subject is { } subject)
            await _storage.SetItemAsync(SignOutMarkKey, new SignOutMark(subject, _clock.GetUtcNow().ToUnixTimeMilliseconds()));
        await SetSessionItemAsync(SignedOutNoticeKey, "1");
        await RemoveSessionItemAsync(SignedInAtKey);
        signIn.SignOut();
    }

    /// <summary>True once after a sign-out.</summary>
    public async Task<bool> TakeSignedOutNoticeAsync()
    {
        if (IsSignedIn || await GetSessionItemAsync(SignedOutNoticeKey) is null)
            return false;

        await RemoveSessionItemAsync(SignedOutNoticeKey);
        return true;
    }

    public void Dispose()
    {
        _state.AuthenticationStateChanged -= OnStateChanged;
        _session.Changed -= OnSessionChanged;
    }

    // A damaged stored session makes the library throw, on every load. It is removed and counts as signed out.
    private async Task<ClaimsPrincipal> ReadStateAsync()
    {
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                return (await _state.GetAuthenticationStateAsync()).User;
            }
            catch (Exception e) when (e is JSException or JsonException)
            {
                await ForgetSessionAsync();
            }
        }

        return new ClaimsPrincipal(new ClaimsIdentity());
    }

    private async Task ApplyAsync(ClaimsPrincipal principal)
    {
        var before = Subject;
        // A new sign-in in this tab, without a page load, ends the "session ended" state.
        var renewed = _session.HasEnded && principal.Identity?.IsAuthenticated == true;
        if (renewed)
            _session.Clear();
        _principal = principal.Identity?.IsAuthenticated == true ? principal : null;

        if (Subject is null)
        {
            Me = null;
            Error = null;
            await RemoveSessionItemAsync(SignedInAtKey);
        }
        else if (Subject != before || renewed)
        {
            if (await GetSessionItemAsync(SignedInAtKey) is null)
                await SetSessionItemAsync(SignedInAtKey, _clock.GetUtcNow().ToUnixTimeMilliseconds().ToString());
            _loading = LoadAsync();
        }

        Changed?.Invoke();
    }

    private async Task LoadAsync()
    {
        if (!await EnsureSessionAsync())
            return;

        IsLoading = true;
        Error = null;
        Changed?.Invoke();
        try
        {
            Me = await _api.GetAsync<Me>("me");
        }
        catch (ApiException e) when (e.Status == HttpStatusCode.Unauthorized)
        {
            Me = null;
            _session.MarkEnded();
        }
        catch (ApiException e)
        {
            Me = null;
            Error = e;
        }

        IsLoading = false;
        Changed?.Invoke();
    }

    // The library has no call for this that works without the provider. The key is the one of its oidc client.
    private async Task ForgetSessionAsync()
    {
        if (_setup.Current is { } provider)
            await RemoveSessionItemAsync($"oidc.user:{provider.Authority}:{provider.ClientId}");
        await RemoveSessionItemAsync(SignedInAtKey);
    }

    private async Task<string?> GetSessionItemAsync(string key)
    {
        try
        {
            return await _js.InvokeAsync<string?>("sessionStorage.getItem", key);
        }
        catch (JSException)
        {
            return null; // Storage is blocked.
        }
    }

    private async Task SetSessionItemAsync(string key, string value)
    {
        try
        {
            await _js.InvokeVoidAsync("sessionStorage.setItem", key, value);
        }
        catch (JSException)
        {
            // Storage is blocked.
        }
    }

    private async Task RemoveSessionItemAsync(string key)
    {
        try
        {
            await _js.InvokeVoidAsync("sessionStorage.removeItem", key);
        }
        catch (JSException)
        {
            // Storage is blocked.
        }
    }

    private void OnSessionChanged() => Changed?.Invoke();

    private async void OnStateChanged(Task<AuthenticationState> task)
    {
        ClaimsPrincipal principal;
        try
        {
            principal = (await task).User;
        }
        catch (Exception)
        {
            // The library could not read the session: the same as signed out. Its own pages report the failure.
            principal = new ClaimsPrincipal(new ClaimsIdentity());
        }

        await ApplyAsync(principal);
    }

    private sealed record SignOutMark(string Subject, long At);
}
