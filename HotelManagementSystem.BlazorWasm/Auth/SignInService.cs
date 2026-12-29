using Common.Contracts.Accounts;
using HotelManagementSystem.BlazorWasm.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.JSInterop;

namespace HotelManagementSystem.BlazorWasm.Auth;

/// <summary>What the API said at start (E1), and the provider this page load was set up for.</summary>
public sealed record GuestSignInConfig(PublicConfig? Config, AuthProviderInfo? Current);

/// <summary>Starts sign-in, registration and sign-out. Pages link to <see cref="Href"/> or call these.</summary>
public sealed class SignInService(GuestSignInConfig setup, NavigationManager navigation, IJSRuntime js)
{
    /// <summary>Where the chosen provider is kept for the tab, because the library takes one per page load.</summary>
    public const string StorageKey = "hms.provider";

    public IReadOnlyList<AuthProviderInfo> Providers => setup.Config?.Providers ?? [];

    /// <summary>False when the API could not be reached at start.</summary>
    public bool IsAvailable => setup.Config is not null;

    /// <summary>Null when the API could not be reached at start: browsing only.</summary>
    public AuthProviderInfo? Current => setup.Current;

    public static string Href(string providerKey, string? returnUrl = null, bool register = false) =>
        $"sign-in/{Uri.EscapeDataString(providerKey)}?returnUrl={Uri.EscapeDataString(ReturnUrl.Local(returnUrl))}"
        + (register ? "&register=true" : "");

    /// <summary>False when there is no such provider, or it cannot be chosen.</summary>
    public async Task<bool> StartAsync(string providerKey, string? returnUrl, bool register)
    {
        var provider = Providers.FirstOrDefault(p => p.Key == providerKey);
        if (provider is null)
            return false;

        try
        {
            await js.InvokeVoidAsync("sessionStorage.setItem", StorageKey, provider.Key);
        }
        catch (JSException) when (provider.Key == Current?.Key)
        {
            // Storage is blocked. The provider of this page load still works.
        }
        catch (JSException)
        {
            // Another one cannot be chosen: reloading would come back here for ever.
            return false;
        }

        if (provider.Key != Current?.Key)
        {
            // A full load: the next start reads the stored key and sets the library up for this provider.
            navigation.NavigateTo(Href(providerKey, returnUrl, register), forceLoad: true, replace: true);
            return true;
        }

        var request = new InteractiveRequestOptions
        {
            Interaction = InteractionType.SignIn,
            ReturnUrl = navigation.ToAbsoluteUri(ReturnUrl.Local(returnUrl)).AbsoluteUri,
        };
        if (register && provider.SupportsRegistration)
            request.TryAddAdditionalParameter("prompt", "create");

        ReplaceNextEntry();
        navigation.NavigateToLogin("authentication/login", request);
        return true;
    }

    // NavigateToLogin always adds a history entry. The page that starts the sign-in must not stay behind it, or Back
    // from the provider would open it again and be sent forward once more.
    private void ReplaceNextEntry()
    {
        IDisposable? registration = null;
        registration = navigation.RegisterLocationChangingHandler(context =>
        {
            registration!.Dispose();
            context.PreventNavigation();
            navigation.NavigateTo(context.TargetLocation,
                new NavigationOptions { ReplaceHistoryEntry = true, HistoryEntryState = context.HistoryEntryState });
            return ValueTask.CompletedTask;
        });
    }

    /// <summary>Ends the app session and the provider session.</summary>
    public void SignOut() => navigation.NavigateToLogout("authentication/logout", navigation.BaseUri);
}
