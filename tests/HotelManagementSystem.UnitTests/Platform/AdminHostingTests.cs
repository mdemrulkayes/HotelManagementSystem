using System.Net;
using Bunit;
using HotelManagementSystem.BlazorServer.Hosting;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.UnitTests.Platform;

public sealed class AdminHostingTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("")]
    [InlineData("ftp://files.example.test")]
    public async Task A_missing_or_bad_public_image_address_stops_startup_and_is_named(string value)
    {
        await using var host = AdminHost.Create(("Images:PublicBaseUrl", value));

        var failure = Assert.ThrowsAny<OptionsValidationException>(() => host.CreateClient());

        Assert.Contains("Images:PublicBaseUrl", failure.Message);
    }

    [Fact]
    public async Task The_catalogue_services_are_registered_and_the_old_repositories_are_not()
    {
        await using var host = AdminHost.Create();
        using var _ = host.CreateClient();
        using var scope = host.Services.CreateScope();
        var services = scope.ServiceProvider;

        Assert.NotNull(services.GetRequiredService<global::Business.Rooms.IRoomAdminService>());
        Assert.NotNull(services.GetRequiredService<global::Business.Catalog.IHotelAdminService>());
        Assert.NotNull(services.GetRequiredService<global::Business.Catalog.ICatalogAdminService>());
        Assert.NotNull(services.GetRequiredService<global::Business.Images.IImageStore>());
        Assert.Null(services.GetService<global::Business.Core.IHotelRepository>());
        Assert.Null(services.GetService<global::Business.Core.IHotelImagesRepository>());
    }

    [Fact]
    public async Task Without_a_database_the_app_is_live_but_not_ready()
    {
        await using var host = AdminHost.Create();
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
        await using var host = AdminHost.Create();
        using var client = host.CreateClient();

        var response = await client.GetAsync(path, Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("_framework/blazor.web.js", await response.Content.ReadAsStringAsync(Token));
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
