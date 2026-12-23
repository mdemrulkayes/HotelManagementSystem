using System.Net;
using HotelManagementSystem.BlazorServer.Auth;
using HotelManagementSystem.UnitTests.Platform;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.UnitTests.Auth;

public sealed class AdminSignInTests
{
    private static readonly TestProvider Provider = new("test");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WebApplicationFactory<BlazorServer.Program> Create(bool reachable = true,
        params (string Key, string Value)[] overrides) =>
        AdminHost.Create(overrides).WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            if (reachable)
                services.PostConfigure<OpenIdConnectOptions>("oidc-test",
                    options => options.ConfigurationManager = Provider.Manager);
        }));

    private static HttpClient Client(WebApplicationFactory<BlazorServer.Program> host) =>
        host.CreateClient(new() { AllowAutoRedirect = false });

    [Fact]
    public async Task Sign_in_goes_to_the_provider_with_PKCE_and_a_query_response()
    {
        await using var host = Create();
        using var client = Client(host);

        var response = await client.GetAsync("/auth/signin?provider=test&returnUrl=/hotel-rooms", Token);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var target = response.Headers.Location!.AbsoluteUri;
        Assert.StartsWith(Provider.Metadata.AuthorizationEndpoint, target);
        Assert.Contains("response_type=code", target);
        // "query" is the default of the code flow, which the handler therefore does not send.
        Assert.DoesNotContain("response_mode=form_post", target);
        Assert.Contains("code_challenge_method=S256", target);
        Assert.Contains("%2Fsignin-oidc%2Ftest", target);
        Assert.All(response.Headers.GetValues("Set-Cookie"),
            cookie => Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task An_unknown_provider_is_not_found()
    {
        await using var host = Create();
        using var client = Client(host);

        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync("/auth/signin?provider=other", Token)).StatusCode);
    }

    [Fact]
    public async Task An_unreachable_provider_leads_back_to_the_sign_in_page()
    {
        await using var host = Create(reachable: false,
            ("Authentication:Providers:test:Authority", "http://127.0.0.1:1/realm"));
        using var client = Client(host);

        var response = await client.GetAsync("/auth/signin?provider=test", Token);

        Assert.Equal("/login?error=unavailable", response.Headers.Location?.OriginalString);
    }

    [Theory]
    [InlineData("/signin-oidc/test?code=forged&state=forged")]
    [InlineData("/signin-oidc/test?error=access_denied")]
    public async Task A_forged_or_refused_return_signs_nobody_in(string path)
    {
        await using var host = Create();
        using var client = Client(host);

        var response = await client.GetAsync(path, Token);

        Assert.Equal("/login?error=failed", response.Headers.Location?.OriginalString);
        Assert.False(response.Headers.TryGetValues("Set-Cookie", out var cookies)
            && cookies.Any(c => c.StartsWith(AdminSession.Cookie + "=", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Sign_out_needs_the_antiforgery_token()
    {
        await using var host = Create();
        using var client = Client(host);

        var response = await client.PostAsync("/auth/signout", new FormUrlEncodedContent([]), Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_missing_client_secret_stops_startup()
    {
        await using var host = Create(overrides: ("Authentication:Providers:test:AdminClientSecret", ""));

        var failure = Assert.ThrowsAny<OptionsValidationException>(() => host.CreateClient());

        Assert.Contains("Authentication:Providers:test:AdminClientSecret", failure.Message);
    }
}
