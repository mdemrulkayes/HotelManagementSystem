using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json;
using HotelManagementSystem.Api.Infrastructure.Email;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.IntegrationTests.Infrastructure;

/// <summary>
/// The real API on a real database, configured with the given sign-in providers (by default the local one). Only the
/// outgoing mail is replaced (by <see cref="Mail"/>); no Stripe key is set, so Stripe is never called.
/// </summary>
internal sealed class ApiFactory(string connectionString, IReadOnlyList<IApiProvider>? providers = null,
    string environment = "Production", IReadOnlyDictionary<string, string>? settings = null,
    Action<IServiceCollection>? services = null)
    : WebApplicationFactory<Api.Program>
{
    public const string Origin = "http://guest.example.test:5103";
    public const string SecondOrigin = "https://second.example.test";

    public CapturedMail Mail { get; } = new();

    public CapturedLog Log { get; } = new();

    private IReadOnlyList<IApiProvider> Providers { get; } = providers ?? [LocalProvider.Primary];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        foreach (var (key, value) in new Dictionary<string, string>
                 {
                     ["ConnectionStrings:DBCS"] = connectionString,
                     ["WasmUrl"] = Origin,
                     ["Cors:GuestOrigins"] = $"{Origin};{SecondOrigin}",
                     ["Email:Host"] = "",
                     ["Stripe:ApiKey"] = "",
                     ["Images:PublicBaseUrl"] = "http://api.example.test",
                 }.Concat(Providers.SelectMany(p => p.Settings())).Concat(settings ?? new Dictionary<string, string>()))
            builder.UseSetting(key, value);

        builder.ConfigureLogging(logging => logging.AddProvider(Log));
        builder.ConfigureTestServices(collection =>
        {
            collection.AddSingleton<IEmailSender>(Mail);
            foreach (var provider in Providers)
                LocalProvider.Register(collection, provider);
            services?.Invoke(collection);
        });
    }

    public HttpClient CreateHttpsClient() =>
        CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    /// <summary>A client that sends the given access token, or none.</summary>
    public HttpClient ClientFor(string? token)
    {
        var client = CreateHttpsClient();
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}

internal static class Responses
{
    public static async Task<JsonElement> JsonAsync(this HttpResponseMessage response,
        System.Net.HttpStatusCode expected = System.Net.HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(expected == response.StatusCode,
            $"Expected {(int)expected}, got {(int)response.StatusCode}: {body}");
        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    /// <summary>Every property name at any depth starts with a lower-case letter (architecture 5.1).</summary>
    public static void AssertCamelCase(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    Assert.True(char.IsLower(property.Name[0]), $"'{property.Name}' is not camelCase in {element}");
                    AssertCamelCase(property.Value);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                    AssertCamelCase(item);
                break;
        }
    }

    /// <summary>problem+json with the code, and a reference id that equals the response header.</summary>
    public static async Task<JsonElement> ProblemAsync(this HttpResponseMessage response,
        System.Net.HttpStatusCode status, string code)
    {
        var json = await response.JsonAsync(status);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal((int)status, json.GetProperty("status").GetInt32());
        Assert.Equal(code, json.GetProperty("code").GetString());
        var reference = json.GetProperty("referenceId").GetString();
        Assert.False(string.IsNullOrWhiteSpace(reference));
        Assert.Equal(reference, Assert.Single(response.Headers.GetValues("X-Reference-Id")));
        return json;
    }

    public static void AssertNoInternals(string body)
    {
        foreach (var leak in new[]
                 {
                     "Exception", "SqlClient", "Microsoft.", "System.", "   at ", ".cs:", "SELECT ", "INSERT ",
                     "FOREIGN KEY", "Server=", "Password=",
                 })
            Assert.DoesNotContain(leak, body);
    }
}

internal sealed class CapturedMail : IEmailSender
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = new();

    public bool IsEnabled => true;

    public Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        Sent.Enqueue(message);
        return Task.FromResult(true);
    }
}

internal sealed class CapturedLog : ILoggerProvider, ILogger
{
    public ConcurrentQueue<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        Entries.Enqueue((logLevel, formatter(state, exception), exception));

    public void Dispose()
    {
    }
}
