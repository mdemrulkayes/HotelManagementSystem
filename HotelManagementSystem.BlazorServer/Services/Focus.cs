using System.Threading.Tasks;
using Microsoft.JSInterop;

namespace HotelManagementSystem.BlazorServer.Services;

/// <summary>Moves keyboard focus to an element by id, for the places where the element that had it is gone.</summary>
public sealed class Focus(IJSRuntime js)
{
    private const string Script = "./_content/HotelManagementSystem.Components/js/hms.js";

    public async Task ByIdAsync(string id)
    {
        try
        {
            await using var module = await js.InvokeAsync<IJSObjectReference>("import", Script);
            await module.InvokeVoidAsync("focusById", id);
        }
        catch (JSDisconnectedException)
        {
            // The circuit is already gone.
        }
    }
}
