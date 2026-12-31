using Microsoft.AspNetCore.Components.WebAssembly.Authentication;

namespace HotelManagementSystem.BlazorWasm.Auth;

/// <summary>
/// The library answers "operation completed" to a return from the provider that it cannot match to a sign-in of this
/// tab (stale, forged or without parameters), and its view then waits for ever. Here that counts as a failed sign-in.
/// The other answer of this kind is inside the hidden frame of a silent renewal, which is gone by then.
/// </summary>
public sealed class SignInCallback(IRemoteAuthenticationService<RemoteAuthenticationState> inner)
    : IRemoteAuthenticationService<RemoteAuthenticationState>
{
    public async Task<RemoteAuthenticationResult<RemoteAuthenticationState>> CompleteSignInAsync(
        RemoteAuthenticationContext<RemoteAuthenticationState> context)
    {
        var result = await inner.CompleteSignInAsync(context);
        if (result.Status == RemoteAuthenticationStatus.OperationCompleted)
            result.Status = RemoteAuthenticationStatus.Failure;
        return result;
    }

    public Task<RemoteAuthenticationResult<RemoteAuthenticationState>> SignInAsync(
        RemoteAuthenticationContext<RemoteAuthenticationState> context) => inner.SignInAsync(context);

    public Task<RemoteAuthenticationResult<RemoteAuthenticationState>> SignOutAsync(
        RemoteAuthenticationContext<RemoteAuthenticationState> context) => inner.SignOutAsync(context);

    public Task<RemoteAuthenticationResult<RemoteAuthenticationState>> CompleteSignOutAsync(
        RemoteAuthenticationContext<RemoteAuthenticationState> context) => inner.CompleteSignOutAsync(context);
}
