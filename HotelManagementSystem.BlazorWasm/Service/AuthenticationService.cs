using Blazored.LocalStorage;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorWasm.Core;

namespace HotelManagementSystem.BlazorWasm.Service;

public class AuthenticationService(ApiClient api, ILocalStorageService localStorage) : IAuthenticationService
{
    private const string UserKey = "UserDetails";
    private const string LoggedInKey = "IsLoggedIn";

    public UserDTO? User { get; private set; }

    public event Action? Changed;

    public async Task Initialize()
    {
        var user = await localStorage.GetItemAsync<UserDTO>(UserKey);
        SetUser(await localStorage.GetItemAsync<bool>(LoggedInKey) ? user : null);
    }

    public async Task<UserDTO> SignIn(AuthenticationDTO model)
    {
        var user = await api.PostAsync<UserDTO>("account/signin", model);
        await localStorage.SetItemAsync(UserKey, user);
        await localStorage.SetItemAsync(LoggedInKey, true);
        SetUser(user);
        return user;
    }

    public async Task Logout()
    {
        await localStorage.RemoveItemAsync(LoggedInKey);
        await localStorage.RemoveItemAsync(UserKey);
        SetUser(null);
    }

    public Task<SuccessModel> SignUp(UserRequestDTO model) => api.PostAsync<SuccessModel>("account/signup", model);

    public Task<SuccessModel> ForgotPassword(ForgotPasswordDTO model) =>
        api.PostAsync<SuccessModel>("account/SendResetPasswordLink", model);

    public Task<SuccessModel> ResetPassword(PasswordResetDTO model) =>
        api.PostAsync<SuccessModel>("account/ResetPassword", model);

    public Task<SuccessModel> ConfirmEmail(ConfirmEmailDTO model) =>
        api.PostAsync<SuccessModel>("account/ConfirmEmail", model);

    private void SetUser(UserDTO? user)
    {
        User = user;
        Changed?.Invoke();
    }
}
