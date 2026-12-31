using System.Net;
using System.Security.Claims;
using Business.Accounts;
using HotelManagementSystem.BlazorServer.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace HotelManagementSystem.UnitTests.Auth;

/// <summary>Signing in while the browser already has a session, with the real cookie handler and ticket store.</summary>
public sealed class SignInSessionTests : IAsyncLifetime
{
    private readonly MemoryTicketStore _tickets = new(TimeProvider.System);
    private WebApplication _app = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication(AdminSession.CookieScheme).AddCookie(AdminSession.CookieScheme, options =>
        {
            options.Cookie.Name = AdminSession.Cookie;
            options.SessionStore = _tickets;
        });
        _app = builder.Build();
        // As the provider's return does it: before anything read the cookie.
        _app.Map("/return", returned => returned.Run(async context =>
        {
            var person = Person(context.Request.Query["sub"]!, context.Request.Query["provider"]!);
            await SignInSession.EndOtherPersonsAsync(context, person);
            await context.SignInAsync(AdminSession.CookieScheme, person);
        }));
        _app.UseAuthentication();
        _app.Run(async context =>
        {
            var result = await context.AuthenticateAsync(AdminSession.CookieScheme);
            await context.Response.WriteAsync(result.Succeeded
                ? $"{result.Principal.FindFirst("sub")!.Value} {result.Principal.FindFirst(AdminSession.SessionClaim)?.Value}"
                : "nobody");
        });
        await _app.StartAsync(Token);
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private static ClaimsPrincipal Person(string subject, string provider) => new(new ClaimsIdentity(
        [new Claim("sub", subject), new Claim(AccountClaims.Provider, provider)], "test"));

    private async Task<string> SignInAsync(string subject, string provider = "test", string? cookie = null)
    {
        using var response = await SendAsync($"/return?sub={subject}&provider={provider}", cookie);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.Single(response.Headers.GetValues("Set-Cookie")).Split(';')[0];
    }

    private async Task<string> WhoAsync(string cookie)
    {
        using var response = await SendAsync("/", cookie);
        return await response.Content.ReadAsStringAsync(Token);
    }

    private async Task<HttpResponseMessage> SendAsync(string path, string? cookie)
    {
        using var client = _app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (cookie is not null)
            request.Headers.Add("Cookie", cookie);
        return await client.SendAsync(request, Token);
    }

    [Fact]
    public async Task The_same_person_keeps_the_session_in_every_tab()
    {
        var first = await SignInAsync("ann");
        var before = await WhoAsync(first);

        var second = await SignInAsync("ann", cookie: first);

        Assert.Matches("^ann .+", before);
        Assert.Equal(before, await WhoAsync(first));
        Assert.Equal(before, await WhoAsync(second));
    }

    [Theory]
    [InlineData("ben", "test")]
    [InlineData("ann", "other")]
    public async Task Another_person_gets_a_new_key_and_the_old_session_ends(string subject, string provider)
    {
        var planted = await SignInAsync("ann");
        var before = await WhoAsync(planted);

        var next = await SignInAsync(subject, provider, planted);

        Assert.Equal("nobody", await WhoAsync(planted));
        Assert.Matches($"^{subject} .+", await WhoAsync(next));
        Assert.NotEqual(before.Split(' ')[1], (await WhoAsync(next)).Split(' ')[1]);
    }

    [Fact]
    public async Task A_key_is_never_renewed_for_another_person()
    {
        var key = await _tickets.StoreAsync(new AuthenticationTicket(Person("ann", "test"), AdminSession.CookieScheme));

        await _tickets.RenewAsync(key, new AuthenticationTicket(Person("ben", "test"), AdminSession.CookieScheme));

        Assert.Null(await _tickets.RetrieveAsync(key));
    }
}
