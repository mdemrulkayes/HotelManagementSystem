using System.Threading.Tasks;
using Common.Contracts.Accounts;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.WebUtilities;

namespace HotelManagementSystem.BlazorServer.Pages.Authentication;

public class ConfirmEmailBase : ComponentBase
{
    [Inject]
    public IAuthenticationService AuthenticationService { get; set; } = default!;
    [Inject]
    public NavigationManager NavigationManager { get; set; } = default!;

    protected string? ErrorMessage { get; private set; }
    protected string? ReferenceId { get; private set; }
    protected string? SuccessMessage { get; private set; }

    protected override async Task OnInitializedAsync()
    {
        var query = QueryHelpers.ParseQuery(NavigationManager.ToAbsoluteUri(NavigationManager.Uri).Query);
        query.TryGetValue("userId", out var userId);
        query.TryGetValue("code", out var code);

        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(code))
        {
            NavigationManager.NavigateTo("/login");
            return;
        }

        try
        {
            var result = await AuthenticationService.ConfirmEmail(
                new ConfirmEmailDTO { UserId = userId.ToString(), Code = code.ToString() });
            SuccessMessage = result.SuccessMessage;
        }
        catch (AccountException e)
        {
            ErrorMessage = e.Message;
            ReferenceId = e.ReferenceId;
        }
    }
}
