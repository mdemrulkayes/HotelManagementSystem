using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace HotelManagementSystem.EndToEndTests.Infrastructure;

/// <summary>The sign-in page of the provider (Keycloak), which both sites send people to.</summary>
internal static partial class KeycloakPage
{
    /// <summary>True while the browser is on the provider's page, whatever its address is in this stack.</summary>
    public static async Task ExpectSignInPageAsync(IPage page) =>
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Sign In", Exact = true })).ToBeVisibleAsync();

    public static async Task SubmitAsync(IPage page, string username, string password)
    {
        await ExpectSignInPageAsync(page);
        await page.GetByLabel("Username or email").FillAsync(username);
        await page.GetByLabel("Password", new() { Exact = true }).FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign In", Exact = true }).ClickAsync();
    }

    public static Regex ProviderAddress() => ProviderPattern();

    [GeneratedRegex(@"/realms/[^/]+/(protocol/openid-connect/auth|login-actions)")]
    private static partial Regex ProviderPattern();
}
