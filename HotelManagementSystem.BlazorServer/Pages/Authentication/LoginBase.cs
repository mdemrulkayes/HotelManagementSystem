using System.Threading.Tasks;
using Common.Contracts.Accounts;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.AspNetCore.Components;

namespace HotelManagementSystem.BlazorServer.Pages.Authentication;

public class LoginBase : ComponentBase
{
    public const string NotAdministratorText =
        "This account can't use the admin site. Sign in with an administrator account.";

    [Inject]
    public IAuthenticationService AuthenticationService { get; set; } = default!;
    [Inject]
    public NavigationManager NavigationManager { get; set; } = default!;

    protected AuthenticationDTO Model { get; } = new();
    protected bool IsProcessStart { get; private set; }
    protected string? ErrorMessage { get; private set; }
    protected string? ReferenceId { get; private set; }

    protected async Task HandleLoginAsync()
    {
        if (IsProcessStart) return;
        IsProcessStart = true;
        ErrorMessage = ReferenceId = null;
        try
        {
            await AuthenticationService.SignIn(Model);
            if (await AuthenticationService.IsUserAuthorized())
            {
                NavigationManager.NavigateTo("/");
                return;
            }

            // Correct password, wrong kind of account: say so instead of bouncing back without a word.
            await AuthenticationService.Logout();
            ErrorMessage = NotAdministratorText;
        }
        catch (AccountException e)
        {
            ErrorMessage = e.Message;
            ReferenceId = e.ReferenceId;
        }

        IsProcessStart = false;
        Model.Password = "";
    }
}
