using System.Text.Json;
using Blazored.LocalStorage;

namespace HotelManagementSystem.BlazorWasm.Service;

internal static class BrowserStore
{
    /// <summary>A stored value, or null. A damaged one is removed, so that it cannot break a page on every visit.</summary>
    public static async Task<T?> ReadAsync<T>(this ILocalStorageService storage, string key) where T : class
    {
        try
        {
            return await storage.GetItemAsync<T>(key);
        }
        catch (JsonException)
        {
            await storage.RemoveItemAsync(key);
            return null;
        }
    }
}
