using System.Net;
using HotelManagementSystem.BlazorWasm.Auth;

namespace HotelManagementSystem.BlazorWasm.Service;

internal static class SignedInCall
{
    /// <summary>Runs a call that needs a sign-in. On 401 the session is over, and the result is null.</summary>
    public static async Task<T?> RunAsync<T>(this SessionMonitor session, Func<Task<T>> call) where T : class
    {
        try
        {
            return await call();
        }
        catch (ApiException e) when (e.Status == HttpStatusCode.Unauthorized)
        {
            session.MarkEnded();
            return null;
        }
    }
}
