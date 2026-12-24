using System.Diagnostics;
using System.Text;

namespace HotelManagementSystem.IntegrationTests.Infrastructure;

/// <summary>
/// Runs the built API as its own process, the way the containers do, so that exit codes and console output are the
/// real ones. It inherits no application setting from the machine and reads no appsettings file.
/// </summary>
internal static class ApiProcess
{
    public sealed record Result(int ExitCode, string Output);

    public static Task<Result> SetupAsync(string connectionString, params (string Key, string Value)[] settings) =>
        RunAsync(["--setup"], [("ConnectionStrings:DBCS", connectionString), .. settings]);

    public static async Task<Result> RunAsync(string[] arguments, (string Key, string Value)[] settings,
        params string[] withoutSettings)
    {
        var assembly = Path.Combine(AppContext.BaseDirectory, "HotelManagementSystem.Api.dll");
        var emptyFolder = Directory.CreateTempSubdirectory("hms-api-");
        try
        {
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                WorkingDirectory = emptyFolder.FullName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.ArgumentList.Add(assembly);
            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);

            string[] prefixes =
            [
                "ASPNETCORE_", "DOTNET_ENVIRONMENT", "ConnectionStrings", "Authentication", "Cors", "Email", "Stripe",
                "Upgrade", "WasmUrl", "Seed", "Images",
            ];
            foreach (var name in start.Environment.Keys.ToList()
                         .Where(k => prefixes.Any(p => k.StartsWith(p, StringComparison.OrdinalIgnoreCase))))
                start.Environment.Remove(name);

            start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
            start.Environment["Images__PublicBaseUrl"] = "http://api.example.test";
            start.Environment["Upgrade__ReportPath"] = Path.Combine(emptyFolder.FullName, "upgrade-report.md");
            foreach (var (key, value) in settings)
                start.Environment[key.Replace(":", "__")] = value;

            foreach (var key in withoutSettings)
                start.Environment.Remove(key.Replace(":", "__"));

            using var process = Process.Start(start)!;
            var output = new StringBuilder();
            void Collect(object _, DataReceivedEventArgs e)
            {
                lock (output)
                    output.AppendLine(e.Data);
            }

            process.OutputDataReceived += Collect;
            process.ErrorDataReceived += Collect;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            limit.CancelAfter(TimeSpan.FromMinutes(3));
            try
            {
                await process.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                lock (output)
                    Assert.Fail($"The API process did not exit. Output:\n{output}");
            }

            lock (output)
                return new Result(process.ExitCode, output.ToString());
        }
        finally
        {
            emptyFolder.Delete(recursive: true);
        }
    }
}
