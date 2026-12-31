#nullable enable
using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace HotelManagementSystem.Hosting;

/// <summary><c>--healthcheck</c>: the container health check, because the .NET images have no curl.</summary>
internal static class HealthCheckCommand
{
    public const string Switch = "--healthcheck";

    public static async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        var configuration = new ConfigurationBuilder().AddEnvironmentVariables("ASPNETCORE_").Build();
        using var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        return await ProbeAsync(client, ReadyAddress(configuration["URLS"], configuration["HTTP_PORTS"]), cancellationToken);
    }

    /// <summary>The app's own plain HTTP address; 8080, the port of the .NET images, when nothing is configured.</summary>
    public static Uri ReadyAddress(string? urls, string? httpPorts)
    {
        var port = Split(urls)
            .Select(BindingAddress.Parse)
            .Where(a => a.Scheme == Uri.UriSchemeHttp)
            .Select(a => (int?)a.Port)
            .FirstOrDefault();

        if (port is null && int.TryParse(Split(httpPorts).FirstOrDefault(), out var parsed))
            port = parsed;

        return new Uri($"http://localhost:{port ?? 8080}/health/ready");
    }

    public static async Task<int> ProbeAsync(HttpClient client, Uri address, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.GetAsync(address, cancellationToken);
            if (response.IsSuccessStatusCode)
                return 0;

            await Console.Error.WriteLineAsync($"Unhealthy: status {(int)response.StatusCode}.");
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            await Console.Error.WriteLineAsync($"Unhealthy: {exception.GetType().Name}.");
        }

        return 1;
    }

    private static string[] Split(string? value) =>
        value?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
}
