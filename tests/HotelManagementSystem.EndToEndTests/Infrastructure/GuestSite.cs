using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace HotelManagementSystem.EndToEndTests.Infrastructure;

/// <summary>What a person does on the guest site to get in and out.</summary>
internal static class GuestSite
{
    public static (string Email, string Password) RequireGuest()
    {
        var account = E2ESettings.Guest;
        Assert.SkipWhen(account is null,
            "No guest account: set HMS_E2E_USER_EMAIL and HMS_E2E_USER_PASSWORD to the demo user of the realm.");
        return account!.Value;
    }

    /// <summary>The "Sign in" link of the header (not the links of rooms that also say "Sign in").</summary>
    public static ILocator HeaderSignIn(IPage page) =>
        page.GetByRole(AriaRole.Link, new() { Name = "Sign in", Exact = true });

    /// <summary>After clicking a sign-in link: through the provider chooser if there is one, to the provider's page.</summary>
    public static async Task ChooseKeycloakAsync(IPage page)
    {
        var chooser = page.GetByRole(AriaRole.Link, new() { Name = "Continue with Keycloak" });
        var providerPage = page.GetByRole(AriaRole.Button, new() { Name = "Sign In", Exact = true });
        await Expect(chooser.Or(providerPage)).ToBeVisibleAsync();
        if (await chooser.CountAsync() > 0)
            await chooser.ClickAsync();
    }

    /// <summary>Signs in from the page the person is on, and waits for the account menu of the signed-in header.</summary>
    public static async Task SignInAsync(IPage page, (string Email, string Password) account)
    {
        await HeaderSignIn(page).ClickAsync();
        await ChooseKeycloakAsync(page);
        await KeycloakPage.SubmitAsync(page, account.Email, account.Password);
        await Expect(HeaderSignIn(page)).ToHaveCountAsync(0);
        await Expect(AccountMenu(page)).ToBeVisibleAsync();
    }

    /// <summary>The button of the account menu, with the person's name; only a signed-in header has it.</summary>
    public static ILocator AccountMenu(IPage page) => page.Locator(".disclosure.account > .disclosure-button");

    /// <summary>
    /// Clicks "Continue to payment" and returns what the API answered. The page leaves for the provider at once, so the
    /// body is read on the way to the browser and not afterwards.
    /// </summary>
    public static async Task<(int Status, string Body)> ContinueToPaymentAsync(IPage page)
    {
        var answer = new TaskCompletionSource<(int, string)>(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/bookings", async route =>
        {
            if (route.Request.Method != "POST")
            {
                await route.ContinueAsync();
                return;
            }

            var response = await route.FetchAsync();
            answer.TrySetResult((response.Status, await response.TextAsync()));
            await route.FulfillAsync(new() { Response = response });
        });
        await page.GetByRole(AriaRole.Button, new() { Name = "Continue to payment" }).ClickAsync();
        return await answer.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    public static async Task SignOutAsync(IPage page)
    {
        await AccountMenu(page).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Sign out", Exact = true }).ClickAsync();
    }
}
