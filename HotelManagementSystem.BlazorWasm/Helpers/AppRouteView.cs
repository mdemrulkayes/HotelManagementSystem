using System.Reflection;
using HotelManagementSystem.BlazorWasm.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace HotelManagementSystem.BlazorWasm.Helpers;

/// <summary>Sends a visitor to sign-in before a page marked <c>[Authorize]</c>.</summary>
public class AppRouteView : RouteView
{
    [Inject]
    public NavigationManager NavigationManager { get; set; } = default!;

    [Inject]
    public IAuthenticationService AuthenticationService { get; set; } = default!;

    protected override void Render(RenderTreeBuilder builder)
    {
        if (RouteData.PageType.GetCustomAttribute<AuthorizeAttribute>() is not null && AuthenticationService.User is null)
        {
            NavigationManager.NavigateTo(ReturnUrl.SignIn(NavigationManager));
            return;
        }

        base.Render(builder);
    }
}
