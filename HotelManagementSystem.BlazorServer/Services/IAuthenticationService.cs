using System.Threading.Tasks;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;

namespace HotelManagementSystem.BlazorServer.Services;

/// <summary>Account calls throw <see cref="AccountException"/> when they fail.</summary>
public interface IAuthenticationService
{
    Task<SuccessModel> SignUp(UserRequestDTO model);
    Task<UserDTO> SignIn(AuthenticationDTO model);
    Task<SuccessModel> ForgotPassword(ForgotPasswordDTO model);
    Task<SuccessModel> ResetPassword(PasswordResetDTO model);
    Task<SuccessModel> ConfirmEmail(ConfirmEmailDTO model);
    Task Logout();
    UserDTO? User { get; }
    bool IsLoggedIn { get; }
    Task Initialize();
    Task<bool> IsUserAuthorized();
}
