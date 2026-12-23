#nullable enable
using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Business.Accounts;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace HotelManagementSystem.BlazorServer.Auth;

/// <summary>
/// Gives the pages written for the old sign-in the person of the provider sign-in. Removed with them (task 2.5).
/// </summary>
public sealed class ProviderAuthenticationService : IAuthenticationService, IDisposable
{
    private const string MovedText = "This is now done at the sign-in provider.";

    private readonly AuthenticationStateProvider _state;

    public ProviderAuthenticationService(AuthenticationStateProvider state)
    {
        _state = state;
        _state.AuthenticationStateChanged += OnChanged;
    }

    public void Dispose() => _state.AuthenticationStateChanged -= OnChanged;

    // The next question reads the new state.
    private void OnChanged(Task<AuthenticationState> task) => User = null;

    public UserDTO? User { get; private set; }

    public bool IsLoggedIn => User is not null;

    public async Task Initialize()
    {
        var principal = (await _state.GetAuthenticationStateAsync()).User;
        User = principal.Identity?.IsAuthenticated == true ? ToUser(AccountClaims.Read(principal)) : null;
    }

    public async Task<bool> IsUserAuthorized()
    {
        // Read again every time: the session may have ended or the roles changed.
        await Initialize();
        return User?.Role is AppRoles.Admin or AppRoles.Developer;
    }

    /// <summary>Sign-out is a POST to <see cref="AdminSession.SignOutPath"/>; a circuit cannot drop the cookie.</summary>
    public Task Logout()
    {
        User = null;
        return Task.CompletedTask;
    }

    public Task<UserDTO> SignIn(AuthenticationDTO model) => throw new NotSupportedException(MovedText);

    public Task<SuccessModel> SignUp(UserRequestDTO model) => throw new AccountException(MovedText, null);

    public Task<SuccessModel> ForgotPassword(ForgotPasswordDTO model) => throw new AccountException(MovedText, null);

    public Task<SuccessModel> ResetPassword(PasswordResetDTO model) => throw new AccountException(MovedText, null);

    public Task<SuccessModel> ConfirmEmail(ConfirmEmailDTO model) => throw new AccountException(MovedText, null);

    private static UserDTO ToUser(AccountResolution account)
    {
        var roles = account.Actor?.Roles;
        return new UserDTO
        {
            Id = account.Actor?.UserId ?? "",
            Name = account.Actor?.Name ?? account.Name ?? account.Email ?? "",
            Email = account.Email ?? "",
            // Empty for a sign-in without a linked account.
            Role = roles is null ? null
                : roles.Contains(AppRoles.Admin) ? AppRoles.Admin
                : roles.Contains(AppRoles.Developer) ? AppRoles.Developer
                : AppRoles.User,
        };
    }
}
