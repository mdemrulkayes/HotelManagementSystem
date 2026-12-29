using System.IO.Compression;
using System.Text;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace HotelManagementSystem.EndToEndTests.Infrastructure;

/// <summary>What a person does on the admin site, and the checks both sites share. All waits are on what the page shows.</summary>
internal static class AdminSite
{
    public static (string Email, string Password) RequireAdmin()
    {
        var account = E2ESettings.Admin;
        Assert.SkipWhen(account is null,
            "No admin account: set HMS_E2E_ADMIN_USER_EMAIL and HMS_E2E_ADMIN_USER_PASSWORD to the demo admin of the realm.");
        return account!.Value;
    }

    /// <summary>
    /// Opens an address and returns once the page is interactive: the pages are prerendered, so a click before the
    /// circuit is alive would be lost. The server's first render batch is the signal.
    /// </summary>
    public static async Task GotoAsync(IPage page, string path)
    {
        var interactive = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Listen(object? _, IWebSocket socket) => socket.FrameReceived += (_, frame) =>
        {
            if (frame.Binary is { } bytes && Encoding.UTF8.GetString(bytes).Contains("JS.RenderBatch"))
                interactive.TrySetResult();
        };
        page.WebSocket += Listen;
        try
        {
            await page.GotoAsync(path);
            await interactive.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        }
        finally
        {
            page.WebSocket -= Listen;
        }
    }

    /// <summary>From the sign-in page to the provider and back; ends on the dashboard, where an Admin lands.</summary>
    public static async Task SignInAsync(IPage page, (string Email, string Password) account)
    {
        await GotoAsync(page, "/login");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("sign ?in|log ?in", System.Text.RegularExpressions.RegexOptions.IgnoreCase) }).ClickAsync();
        await KeycloakPage.SubmitAsync(page, account.Email, account.Password);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Dashboard", Exact = true })).ToBeVisibleAsync();
    }

    public static ILocator Heading(IPage page, string name) =>
        page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true });

    public static ILocator Row(IPage page, string text) =>
        page.GetByRole(AriaRole.Row).Filter(new() { HasText = text });

    public static ILocator Row(ILocator scope, string text) =>
        scope.GetByRole(AriaRole.Row).Filter(new() { HasText = text });

    /// <summary>The error summary of a failed save, with one link per problem.</summary>
    public static ILocator ErrorSummary(IPage page) => page.Locator("#error-summary");

    public static async Task AssertNoAxeViolationsAsync(IPage page, params string[] ignoredRules)
    {
        var result = await page.RunAxe(new AxeRunOptions
        {
            RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"] },
            Rules = ignoredRules.ToDictionary(rule => rule, _ => new RuleOptions { Enabled = false }),
        });

        Assert.True(result.Violations.Length == 0, string.Join('\n', result.Violations.Select(v =>
            $"{v.Id} ({v.Impact}): {v.Help} at {string.Join(", ", v.Nodes.Select(n => $"{n.Target}: {string.Join("; ", n.Any.Concat(n.All).Concat(n.None).Select(c => c.Message))}"))}")));
    }

    /// <summary>With <c>HMS_E2E_SCREENSHOTS</c> set to a folder, a full-page picture of what a person would see.</summary>
    public static async Task ShotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("HMS_E2E_SCREENSHOTS") is not { Length: > 0 } folder)
            return;
        Directory.CreateDirectory(folder);
        await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"{name}-{page.ViewportSize?.Width}.png"), FullPage = true });
    }

    /// <summary>A valid PNG of one colour, so that two photos can be told apart by what they show.</summary>
    public static byte[] Png(byte red, byte green, byte blue, int width = 160, int height = 100)
    {
        var raw = new MemoryStream();
        for (var y = 0; y < height; y++)
        {
            raw.WriteByte(0);
            for (var x = 0; x < width; x++)
            {
                raw.WriteByte(red);
                raw.WriteByte(green);
                raw.WriteByte(blue);
            }
        }

        var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
            zlib.Write(raw.ToArray());

        var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        WriteInt(header, 0, width);
        WriteInt(header, 4, height);
        header[8] = 8; // bits per channel
        header[9] = 2; // RGB
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream stream, string type, byte[] data)
    {
        var length = new byte[4];
        WriteInt(length, 0, data.Length);
        stream.Write(length);
        var body = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        stream.Write(body);
        var crc = new byte[4];
        WriteInt(crc, 0, (int)Crc32(body));
        stream.Write(crc);
    }

    private static void WriteInt(byte[] target, int offset, int value)
    {
        target[offset] = (byte)(value >> 24);
        target[offset + 1] = (byte)(value >> 16);
        target[offset + 2] = (byte)(value >> 8);
        target[offset + 3] = (byte)value;
    }

    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }

        return ~crc;
    }
}
