using System.Threading.Tasks;
using Common.Contracts.Accounts;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.AspNetCore.Components;

namespace HotelManagementSystem.BlazorServer.Pages.Authentication;

public class ForgotPasswordBase : ComponentBase
{
    [Inject]
    public IAuthenticationService AuthenticationService { get; set; } = default!;

    protected ForgotPasswordDTO Model { get; private set; } = new();
    protected bool IsProcessStart { get; private set; }
    protected string? ErrorMessage { get; private set; }
    protected string? ReferenceId { get; private set; }
    protected string? SuccessMessage { get; private set; }

    protected async Task HandleForgotPasswordAsync()
    {
        if (IsProcessStart) return;
        IsProcessStart = true;
        ErrorMessage = ReferenceId = SuccessMessage = null;
        try
        {
            var result = await AuthenticationService.ForgotPassword(Model);
            SuccessMessage = result.SuccessMessage;
            Model = new ForgotPasswordDTO();
        }
        catch (AccountException e)
        {
            ErrorMessage = e.Message;
            ReferenceId = e.ReferenceId;
        }
        IsProcessStart = false;
    }
}
