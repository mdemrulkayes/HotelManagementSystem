using System.Text;
using System.Text.RegularExpressions;
using HotelManagementSystem.EndToEndTests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace HotelManagementSystem.EndToEndTests;

/// <summary>
/// AC-M7-01: the admin sign-in page renders, is interactive and reaches the API. Slice 2 replaces the password form
/// with provider sign-in, and this test with it.
/// </summary>
public sealed partial class AdminSmokeTests(BrowserFixture browser) : BrowserTest(browser)
{
    [Fact]
    public async Task M7_01_the_sign_in_page_refuses_a_wrong_password_with_a_message()
    {
        var page = await AdminPageAsync();
        // The page is prerendered. Typing before the circuit has rendered would be lost.
        var interactive = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.WebSocket += (_, socket) => socket.FrameReceived += (_, frame) =>
        {
            if (frame.Binary is { } bytes && Encoding.UTF8.GetString(bytes).Contains("JS.RenderBatch"))
                interactive.TrySetResult();
        };
        await page.GotoAsync("/login");
        await interactive.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        await Expect(page.GetByRole(AriaRole.Heading, new() { NameRegex = SignInText() })).ToBeVisibleAsync();
        await page.GetByLabel("Email").FillAsync($"nobody-{Guid.NewGuid():N}@example.test");
        await page.GetByLabel("Password").FillAsync("Wrong!Pass1");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = SignInText() }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Alert).Filter(new() { HasText = "Username and password does not match" }))
            .ToBeVisibleAsync();
        await Expect(page).ToHaveURLAsync(SignInAddress());
    }

    [GeneratedRegex("sign ?in|log ?in", RegexOptions.IgnoreCase)]
    private static partial Regex SignInText();

    [GeneratedRegex("/login$")]
    private static partial Regex SignInAddress();
}
