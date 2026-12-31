using Microsoft.JSInterop;

namespace HotelManagementSystem.Components;

/// <summary>
/// Calls into the library's one script module (a file, not an inline script, so a strict content policy allows it).
/// </summary>
internal sealed class Interop(IJSRuntime js) : IAsyncDisposable
{
    private const string Path = "./_content/HotelManagementSystem.Components/js/hms.js";

    private IJSObjectReference? _module;

    public async Task InvokeAsync(string function, params object?[] args)
    {
        try
        {
            _module ??= await js.InvokeAsync<IJSObjectReference>("import", Path);
            await _module.InvokeVoidAsync(function, args);
        }
        catch (JSDisconnectedException)
        {
            // The Blazor Server circuit is already gone.
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is null) return;
        try
        {
            await _module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
            // The Blazor Server circuit is already gone.
        }
    }
}
