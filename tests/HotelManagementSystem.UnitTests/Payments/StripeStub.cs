using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.UnitTests.Payments;

/// <summary>A request the stand-in received.</summary>
internal sealed record StubRequest(string Method, string Path, IReadOnlyDictionary<string, string> Form,
    IReadOnlyDictionary<string, string> Headers);

/// <summary>
/// A local HTTP server that answers like Stripe's API, so that the gateway mapping can be tested without the real
/// service (architecture 6.8). It exists only in the test project.
/// </summary>
internal sealed class StripeStub : IAsyncDisposable
{
    private readonly WebApplication _app;
    public ConcurrentQueue<StubRequest> Requests { get; } = new();

    /// <summary>Answers a request; the default is 404.</summary>
    public Func<StubRequest, Task<(int Status, string Json)>> Handler { get; set; } =
        _ => Task.FromResult((404, Error("resource_missing")));

    private StripeStub(WebApplication app, string url)
    {
        _app = app;
        Url = url;
    }

    public string Url { get; }

    public static async Task<StripeStub> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(options => options.Listen(System.Net.IPAddress.Loopback, 0));
        var app = builder.Build();
        StripeStub? stub = null;
        app.MapFallback(async context =>
        {
            var form = new Dictionary<string, string>();
            if (context.Request.HasFormContentType)
                foreach (var pair in await context.Request.ReadFormAsync())
                    form[pair.Key] = pair.Value.ToString();
            var headers = context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            var request = new StubRequest(context.Request.Method, context.Request.Path.Value ?? "", form, headers);
            stub!.Requests.Enqueue(request);
            var (status, json) = await stub.Handler(request);
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(json);
        });
        await app.StartAsync();
        var url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        stub = new StripeStub(app, url);
        return stub;
    }

    public static string Error(string code, string type = "invalid_request_error") =>
        $$$"""{"error":{"type":"{{{type}}}","code":"{{{code}}}","message":"stub"}}""";

    public static string Session(string id = "cs_test_1", string status = "open", string paymentStatus = "unpaid",
        string reference = "42", long amount = 11000, string currency = "usd", string? intent = null) =>
        $$$"""
        {"id":"{{{id}}}","object":"checkout.session","url":"https://checkout.stripe.test/pay/{{{id}}}","status":"{{{status}}}",
         "payment_status":"{{{paymentStatus}}}","client_reference_id":{{{(reference is null ? "null" : $"\"{reference}\"")}}},
         "amount_total":{{{amount}}},"currency":"{{{currency}}}","payment_intent":{{{(intent is null ? "null" : $"\"{intent}\"")}}}}
        """;

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
