using Common.Contracts.Accounts;
using Common.Contracts.Shared;

namespace HotelManagementSystem.BlazorWasm.Core;

public interface IAuthenticationService
{
    /// <summary>The signed-in user, or null for a visitor.</summary>
    UserDTO? User { get; }

    /// <summary>Raised after sign-in, sign-out and loading the stored session.</summary>
    event Action? Changed;

    Task Initialize();
    Task<UserDTO> SignIn(AuthenticationDTO model);
    Task Logout();
    Task<SuccessModel> SignUp(UserRequestDTO model);
    Task<SuccessModel> ForgotPassword(ForgotPasswordDTO model);
    Task<SuccessModel> ResetPassword(PasswordResetDTO model);
    Task<SuccessModel> ConfirmEmail(ConfirmEmailDTO model);
}
