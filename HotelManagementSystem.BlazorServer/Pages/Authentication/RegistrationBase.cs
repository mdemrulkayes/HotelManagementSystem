using System.Threading.Tasks;
using Common.Contracts.Accounts;
using HotelManagementSystem.BlazorServer.Models.ViewModels;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.AspNetCore.Components;

namespace HotelManagementSystem.BlazorServer.Pages.Authentication;

public class RegistrationBase : ComponentBase
{
    [Inject]
    public IAuthenticationService AuthenticationService { get; set; } = default!;

    protected UserRegistrationVm Model { get; private set; } = new();
    protected bool IsProcessStart { get; private set; }
    protected string? ErrorMessage { get; private set; }
    protected string? ReferenceId { get; private set; }
    protected string? SuccessMessage { get; private set; }

    protected async Task HandleRegistrationAsync()
    {
        if (IsProcessStart) return;
        IsProcessStart = true;
        ErrorMessage = ReferenceId = SuccessMessage = null;
        try
        {
            var result = await AuthenticationService.SignUp(new UserRequestDTO
            {
                Name = Model.Name,
                Email = Model.Email,
                PhoneNo = Model.PhoneNo,
                Password = Model.Password,
                ConfirmPassword = Model.ConfirmPassword,
                UserRole = Model.UserRole
            });
            SuccessMessage = result.SuccessMessage;
            Model = new UserRegistrationVm();
        }
        catch (AccountException e)
        {
            ErrorMessage = e.Message;
            ReferenceId = e.ReferenceId;
        }
        IsProcessStart = false;
    }
}
