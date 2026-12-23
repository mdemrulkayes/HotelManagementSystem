using System.Net;
using HotelManagementSystem.BlazorWasm.Core;
using HotelManagementSystem.BlazorWasm.Helpers;
using Microsoft.AspNetCore.Components;

namespace HotelManagementSystem.BlazorWasm.Service;

internal static class SignedInCall
{
    /// <summary>Runs a call with the user's token. On 401 the session is over: sign out and go to sign-in.</summary>
    public static async Task<T?> RunAsync<T>(this IAuthenticationService authentication, NavigationManager navigation,
        Func<string?, Task<T>> call) where T : class
    {
        try
        {
            return await call(authentication.User?.Token);
        }
        catch (ApiException e) when (e.Status == HttpStatusCode.Unauthorized)
        {
            var signIn = ReturnUrl.SignIn(navigation);
            await authentication.Logout();
            navigation.NavigateTo(signIn);
            return null;
        }
    }
}
