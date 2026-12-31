using System.Net.Http.Headers;
using HotelManagementSystem.BlazorWasm.Service;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.JSInterop;

namespace HotelManagementSystem.BlazorWasm.Auth;

/// <summary>
/// Adds the access token of a signed-in person to calls to the API, and to nothing else. Asking the library for the
/// token renews it when needed. Without a token the call still goes out: public addresses keep working, and the API
/// answers 401 on the others.
/// </summary>
public sealed class ApiTokenHandler : DelegatingHandler
{
    private readonly ApiSettings _api;
    private readonly AuthenticationStateProvider _state;
    private readonly SessionMonitor _session;
    private readonly IAccessTokenProvider? _tokens;

    // Read once, then replaced whenever the library reports a change.
    private Task<AuthenticationState>? _current;

    public ApiTokenHandler(ApiSettings api, AuthenticationStateProvider state, SessionMonitor session,
        IAccessTokenProvider? tokens)
    {
        _api = api;
        _state = state;
        _session = session;
        _tokens = tokens;
        _state.AuthenticationStateChanged += OnChanged;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (_tokens is not null && request.Headers.Authorization is null && IsApi(request.RequestUri)
            && (await (_current ??= _state.GetAuthenticationStateAsync())).User.Identity?.IsAuthenticated == true)
        {
            try
            {
                var result = await _tokens.RequestAccessToken();
                if (result.TryGetToken(out var token))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Value);
                    _session.Clear();
                }
                else
                {
                    _session.MarkEnded();
                }
            }
            catch (JSException)
            {
                // The renewal could not be attempted, for instance while the provider is unreachable.
                _session.MarkEnded();
            }
        }

        return await base.SendAsync(request, cancellationToken);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _state.AuthenticationStateChanged -= OnChanged;

        base.Dispose(disposing);
    }

    private void OnChanged(Task<AuthenticationState> task) => _current = task;

    private bool IsApi(Uri? address) => _api.BaseAddress is { } root && address is not null
        && address.AbsoluteUri.StartsWith(root.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
}
