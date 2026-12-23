using System.Threading.Tasks;
using Common.Contracts.Accounts;
using HotelManagementSystem.BlazorServer.Models.ViewModels;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.WebUtilities;

namespace HotelManagementSystem.BlazorServer.Pages.Authentication;

public class ResetPasswordBase : ComponentBase
{
    [Inject]
    public IAuthenticationService AuthenticationService { get; set; } = default!;
    [Inject]
    public NavigationManager NavigationManager { get; set; } = default!;

    protected ResetPasswordVm Model { get; private set; } = new();
    protected bool IsProcessStart { get; private set; }
    protected string? ErrorMessage { get; private set; }
    protected string? ReferenceId { get; private set; }
    protected string? SuccessMessage { get; private set; }

    protected override void OnInitialized()
    {
        var query = QueryHelpers.ParseQuery(NavigationManager.ToAbsoluteUri(NavigationManager.Uri).Query);
        query.TryGetValue("userid", out var userId);
        query.TryGetValue("token", out var token);
        Model.UserId = userId.ToString();
        Model.Token = token.ToString();

        if (string.IsNullOrWhiteSpace(Model.UserId) || string.IsNullOrWhiteSpace(Model.Token))
            NavigationManager.NavigateTo("/forgot-password");
    }

    protected async Task HandleResetPasswordAsync()
    {
        if (IsProcessStart) return;
        IsProcessStart = true;
        ErrorMessage = ReferenceId = SuccessMessage = null;
        try
        {
            var result = await AuthenticationService.ResetPassword(new PasswordResetDTO
            {
                UserId = Model.UserId,
                Token = Model.Token,
                NewPassword = Model.NewPassword,
                ConfirmNewPassword = Model.ConfirmNewPassword
            });
            SuccessMessage = result.SuccessMessage;
            Model = new ResetPasswordVm { UserId = Model.UserId, Token = Model.Token };
        }
        catch (AccountException e)
        {
            ErrorMessage = e.Message;
            ReferenceId = e.ReferenceId;
        }
        IsProcessStart = false;
    }
}
