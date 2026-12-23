using System.Security.Claims;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorWasm.Core;
using HotelManagementSystem.BlazorWasm.Service;
using Microsoft.AspNetCore.Components.Authorization;

namespace HotelManagementSystem.BlazorWasm.Auth;

/// <summary>
/// Gives the pages written for the old sign-in the person of the provider sign-in. Removed with them (task 2.4). Id is
/// the provider's subject, not the account id, and there is no token or role here: <c>GET /api/me</c> has the account.
/// </summary>
public sealed class ProviderAuthenticationService : IAuthenticationService, IDisposable
{
    private const string MovedText = "This is now done at the sign-in provider.";

    private readonly AuthenticationStateProvider _state;
    private readonly SessionMonitor _session;

    public ProviderAuthenticationService(AuthenticationStateProvider state, SessionMonitor session)
    {
        _state = state;
        _session = session;
        _state.AuthenticationStateChanged += OnChanged;
    }

    public UserDTO? User { get; private set; }

    public event Action? Changed;

    public async Task Initialize() => Set((await _state.GetAuthenticationStateAsync()).User);

    /// <summary>Forgets the person after the API refused the token. Sign-out is <see cref="SignInService.SignOut"/>.</summary>
    public Task Logout()
    {
        _session.MarkEnded();
        User = null;
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public Task<UserDTO> SignIn(AuthenticationDTO model) => throw new ApiException(MovedText);

    public Task<SuccessModel> SignUp(UserRequestDTO model) => throw new ApiException(MovedText);

    public Task<SuccessModel> ForgotPassword(ForgotPasswordDTO model) => throw new ApiException(MovedText);

    public Task<SuccessModel> ResetPassword(PasswordResetDTO model) => throw new ApiException(MovedText);

    public Task<SuccessModel> ConfirmEmail(ConfirmEmailDTO model) => throw new ApiException(MovedText);

    public void Dispose() => _state.AuthenticationStateChanged -= OnChanged;

    private async void OnChanged(Task<AuthenticationState> task)
    {
        try
        {
            Set((await task).User);
        }
        catch (Exception)
        {
            // The library could not read the session: the same as signed out. Its own pages report the failure.
            Set(new ClaimsPrincipal(new ClaimsIdentity()));
        }
    }

    private void Set(ClaimsPrincipal principal)
    {
        var id = principal.FindFirst("sub")?.Value;
        User = principal.Identity?.IsAuthenticated == true
            ? new UserDTO
            {
                Id = id ?? "",
                Name = principal.FindFirst("name")?.Value ?? principal.FindFirst("email")?.Value ?? "Account",
                Email = principal.FindFirst("email")?.Value ?? "",
            }
            : null;
        Changed?.Invoke();
    }
}
