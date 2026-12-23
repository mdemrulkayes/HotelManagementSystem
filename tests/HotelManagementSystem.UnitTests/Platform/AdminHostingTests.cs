using System.Net;
using Bunit;
using HotelManagementSystem.BlazorServer.Hosting;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.UnitTests.Platform;

public sealed class AdminHostingTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    private static WebApplicationFactory<BlazorServer.Program> Create(string apiAddress = "http://api/api/") =>
        new WebApplicationFactory<BlazorServer.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DBCS", ApiHost.UnreachableDatabase);
            builder.UseSetting("Api:BaseAddress", apiAddress);
        });

    [Fact]
    public async Task Without_a_database_the_app_is_live_but_not_ready()
    {
        await using var host = Create();
        using var client = host.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live", Token)).StatusCode);
        var ready = await client.GetAsync("/health/ready", Token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.True(ready.Headers.Contains("X-Reference-Id"));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/login")]
    [InlineData("/logout")]
    public async Task Existing_page_addresses_serve_the_app(string path)
    {
        await using var host = Create();
        using var client = host.CreateClient();

        var response = await client.GetAsync(path, Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("_framework/blazor.web.js", await response.Content.ReadAsStringAsync(Token));
    }

    [Fact]
    public async Task A_missing_api_address_stops_startup()
    {
        await using var host = Create(apiAddress: "");

        var failure = Assert.ThrowsAny<OptionsValidationException>(() => host.CreateClient());

        Assert.Contains("Api:BaseAddress", failure.Message);
    }

    [Fact]
    public async Task A_failing_page_shows_a_reference_and_no_exception_text()
    {
        await using var context = new BunitContext();
        RenderFragment failing = builder =>
        {
            builder.OpenComponent<Failing>(0);
            builder.CloseComponent();
        };

        var page = context.Render<ReferencedErrorBoundary>(p => p.Add(b => b.ChildContent, failing));

        Assert.Contains("Reference:", page.Markup);
        Assert.DoesNotContain("secret detail", page.Markup);
    }

    private sealed class Failing : ComponentBase
    {
        protected override void OnInitialized() => throw new InvalidOperationException("secret detail");
    }
}
