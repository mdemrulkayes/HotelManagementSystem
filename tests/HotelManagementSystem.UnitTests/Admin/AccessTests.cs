using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Business.Accounts;
using Bunit;
using Common.Contracts.Accounts;
using HotelManagementSystem.BlazorServer;
using HotelManagementSystem.BlazorServer.Auth;
using HotelManagementSystem.BlazorServer.Services;
using HotelManagementSystem.BlazorServer.Shared;
using HotelManagementSystem.UnitTests.Platform;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ProfilePage = HotelManagementSystem.BlazorServer.Pages.Profile;

namespace HotelManagementSystem.UnitTests.Admin;

/// <summary>Who can open which page (M5-06), the refusal texts and the profile (S3-01).</summary>
public sealed class AccessTests : BunitContext
{
    private const string NoRoleText = "This account can't use the admin site. Ask an administrator for access.";

    private static readonly string[] OpenRoutes = ["/login", "/unauthorize", "/not-found"];
    private const string SignOutPage = "/logout";

    /// <summary>Hotels, room types and amenities are for an Admin only (requirements section 4).</summary>
    private static readonly string[] AdminOnlyRoutes = ["/hotels", "/hotels/create", "/hotels/edit/{Id:int}", "/types-and-amenities", "/bookings", "/bookings/{Id:int}", "/reviews"];

    /// <summary>Every routable page of the admin site, so that a new one is covered without being listed.</summary>
    private static readonly IReadOnlyList<(Type Page, string Template)> Pages = typeof(Program).Assembly.GetTypes()
        .SelectMany(type => type.GetCustomAttributes<RouteAttribute>(), (type, route) => (type, route.Template))
        .ToList();

    private static IEnumerable<string> ProtectedAddresses => Pages.Select(p => p.Template)
        .Except(OpenRoutes).Select(template => template.Replace("{Id:int}", "1"));

    private readonly FakeState _state = new();
    private readonly FakeAccounts _accounts = new();
    private readonly Recorder _log = new();

    public AccessTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<AuthenticationStateProvider>(_state);
        Services.AddCascadingAuthenticationState();
        Services.AddAuthorizationCore();
        // bUnit registers stand-ins that refuse to run; the real policy evaluation is what is tested here.
        Services.AddSingleton<IAuthorizationPolicyProvider, DefaultAuthorizationPolicyProvider>();
        Services.AddSingleton<IAuthorizationService, DefaultAuthorizationService>();
        Services.AddSingleton<ILoggerProvider>(_log);
        Services.AddSingleton<IAccountService>(_accounts);
    }

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public void The_admin_only_pages_all_exist()
    {
        Assert.Equal(AdminOnlyRoutes.Order(), Pages.Select(p => p.Template).Intersect(AdminOnlyRoutes).Order());
    }

    [Fact]
    public void Every_page_needs_an_admin_role_unless_it_is_listed_here()
    {
        Assert.NotEmpty(Pages);
        foreach (var (page, template) in Pages)
        {
            var authorize = page.GetCustomAttributes<AuthorizeAttribute>(inherit: true).ToList();
            if (OpenRoutes.Contains(template))
                Assert.Empty(authorize);
            else if (template == SignOutPage)
                Assert.Single(authorize);
            else if (AdminOnlyRoutes.Contains(template))
                Assert.True(authorize.Any(a => a.Roles == AdminAccess.AdminOnly), $"{template} is not for an Admin only.");
            else
                Assert.True(authorize.Any(a => a.Roles == AdminAccess.Roles), $"{template} is not protected.");
        }
    }

    [Fact]
    public async Task The_first_request_of_a_visitor_to_any_protected_page_leads_to_sign_in()
    {
        await using var host = AdminHost.Create();
        using var client = host.CreateClient(new() { AllowAutoRedirect = false });

        foreach (var address in ProtectedAddresses)
        {
            var response = await client.GetAsync(address, Token);

            Assert.True(response.StatusCode == HttpStatusCode.Redirect, $"{address}: {response.StatusCode}");
            Assert.StartsWith("/login?returnUrl=", response.Headers.Location!.PathAndQuery);
        }

        foreach (var address in OpenRoutes.Append("/health/live").Append("/css/admin.css"))
        {
            var response = await client.GetAsync(address, Token);

            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{address}: {response.StatusCode}");
        }
    }

    [Theory]
    [InlineData(AppRoles.User)]
    [InlineData(AppRoles.Developer)]
    [InlineData(AppRoles.Admin)]
    public async Task The_first_request_of_a_signed_in_person_is_judged_by_the_role(string role)
    {
        await using var host = AdminHost.Create().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, RoleHandler>(RoleHandler.Scheme, null);
            services.PostConfigure<AuthenticationOptions>(o => o.DefaultScheme = RoleHandler.Scheme);
        }));
        using var client = host.CreateClient(new() { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add(RoleHandler.Header, role);

        foreach (var address in ProtectedAddresses)
        {
            var adminOnly = AdminOnlyRoutes.Any(r => r.Replace("{Id:int}", "1") == address);
            var allowed = role == AppRoles.Admin || (role == AppRoles.Developer && !adminOnly) || address == SignOutPage;
            var response = await client.GetAsync(address, Token);

            Assert.True(response.StatusCode == (allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden),
                $"{address}: {response.StatusCode}");
        }
    }

    [Fact]
    public async Task With_the_real_scheme_a_refusal_goes_to_the_access_denied_page()
    {
        await using var host = AdminHost.Create();
        var cookie = host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(AdminSession.CookieScheme);

        Assert.Equal("/unauthorize", cookie.AccessDeniedPath.Value);
    }

    private IRenderedComponent<Routes> Open(string route, ClaimsPrincipal user, bool failureExpected = false)
    {
        _state.SignIn(user);
        Services.GetRequiredService<NavigationManager>().NavigateTo(route);
        var page = Render<Routes>();
        if (!failureExpected) Assert.Empty(_log.Errors);
        return page;
    }

    [Theory]
    [InlineData(LinkStatus.Ok, NoRoleText)]
    [InlineData(LinkStatus.EmailUnverified,
        "We couldn't connect your earlier bookings. Your email address isn't verified with Test Provider. Ask the hotel to verify it, then sign in again.")]
    [InlineData(LinkStatus.LinkedElsewhere,
        "We couldn't connect your earlier bookings. That account is linked to a different sign-in. Sign in the way you did before, or ask the hotel for help.")]
    public void A_refused_account_gets_the_text_of_its_link_status(LinkStatus status, string text)
    {
        var page = Open("/profile", FakeState.Principal(AppRoles.User, status));

        Assert.Equal(text, page.Find(".banner p").TextContent);
        Assert.Contains("Sign out", page.Find("main form button").TextContent);
        Assert.Empty(page.FindAll(".profile"));
        Assert.DoesNotContain(page.FindAll("nav a"), a => a.GetAttribute("href") is "hotel-rooms" or "profile");
    }

    [Theory]
    [InlineData("/hotels")]
    [InlineData("/hotels/create")]
    [InlineData("/types-and-amenities")]
    public void A_developer_on_an_admin_page_is_told_so_and_led_to_the_rooms(string route)
    {
        var page = Open(route, FakeState.Principal(AppRoles.Developer));

        Assert.Equal("Access denied", page.Find("h1").TextContent);
        Assert.Equal(AccessDenied.StaffText, page.Find(".banner p").TextContent);
        Assert.Equal("hotel-rooms", page.Find("main a.btn").GetAttribute("href"));
        Assert.Equal(["hotel-rooms", "profile"], page.Find(".sidebar nav").QuerySelectorAll("a").Select(a => a.GetAttribute("href")));
    }

    [Fact]
    public void A_signed_in_person_without_a_staff_role_is_not_sent_home_to_the_same_text()
    {
        var page = Open("/hotel-rooms", FakeState.Principal(AppRoles.User));

        Assert.DoesNotContain("Go home", page.Markup);
        Assert.Empty(page.FindAll("main a.btn"));
        var button = page.Find("main form button");
        Assert.Equal("Sign out and use another account", button.TextContent);
        Assert.Equal("/auth/signout", page.Find("main form").GetAttribute("action"));
    }

    [Fact]
    public void A_visitor_inside_the_app_is_asked_to_sign_in()
    {
        var page = Open("/profile", FakeState.Anonymous);

        Assert.Contains("Sign in to continue.", page.Markup);
        Assert.Empty(page.FindAll(".profile"));
    }

    [Theory]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.Developer)]
    public void An_admin_role_sees_rooms_profile_and_sign_out_and_only_an_admin_sees_the_catalogue(string role)
    {
        var page = Open("/profile", FakeState.Principal(role));

        var navigation = page.Find(".sidebar nav");
        string[] expected = role == AppRoles.Admin
            ? ["", "hotel-rooms", "bookings", "reviews", "hotels", "types-and-amenities", "profile"]
            : ["hotel-rooms", "profile"];
        Assert.Equal(expected, navigation.QuerySelectorAll("a").Select(a => a.GetAttribute("href")));
        Assert.Equal("/auth/signout", navigation.QuerySelector("form")!.GetAttribute("action"));
        Assert.Single(page.FindAll(".profile"));
    }

    [Fact]
    public void The_profile_shows_the_account_and_saves_the_phone()
    {
        var page = Open("/profile", FakeState.Principal(AppRoles.Admin));
        Assert.Contains("ada@example.test", page.Find("dl").TextContent);
        var link = page.Find("a[target=_blank]");
        Assert.Equal("https://provider.test/account", link.GetAttribute("href"));
        Assert.Contains("(opens in a new tab)", link.TextContent);

        page.Find("input[type=tel]").Change("+61 400 000 000");
        page.Find(".profile form").Submit();

        Assert.Equal("+61 400 000 000", _accounts.Phone);
        Assert.Contains("Phone number saved.", page.Markup);
    }

    [Fact]
    public void An_invalid_phone_is_explained_on_the_field_and_no_link_shows_without_an_address()
    {
        _accounts.AccountUrl = null;
        var page = Open("/profile", FakeState.Principal(AppRoles.Admin));

        page.Find("input[type=tel]").Change("abc");
        page.Find(".profile form").Submit();

        Assert.Equal("true", page.Find("input[type=tel]").GetAttribute("aria-invalid"));
        Assert.Contains("Use 5 to 32 digits", page.Find(".field-error").TextContent);
        Assert.Empty(page.FindAll("a[target=_blank]"));
    }

    [Fact]
    public void A_profile_that_cannot_be_loaded_shows_a_reference_only()
    {
        _accounts.Failure = new InvalidOperationException("secret detail");

        var page = Open("/profile", FakeState.Principal(AppRoles.Admin), failureExpected: true);

        Assert.Contains("Reference:", page.Markup);
        Assert.DoesNotContain("secret detail", page.Markup);
    }

    private sealed class Recorder : ILoggerProvider, ILogger
    {
        public List<string> Errors { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) Errors.Add(exception?.ToString() ?? formatter(state, exception));
        }

        public void Dispose()
        {
        }
    }

    private sealed class RoleHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public new const string Scheme = "roles";
        public const string Header = "X-Test-Role";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(
            Request.Headers.TryGetValue(Header, out var role)
                ? AuthenticateResult.Success(new AuthenticationTicket(FakeState.Principal(role.ToString()), Scheme))
                : AuthenticateResult.NoResult());
    }
}
