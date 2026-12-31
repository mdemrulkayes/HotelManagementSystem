#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Business.Accounts;
using Business.Shared;
using Common.Contracts.Accounts;
using HotelManagementSystem.Hosting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.Net.Http.Headers;

namespace HotelManagementSystem.Api.Infrastructure.Auth;

/// <summary>Bearer token checks and the access policies of the API (architecture 4.4).</summary>
public static class AuthExtensions
{
    /// <summary>Reads the unverified issuer only to choose which provider's scheme checks the token.</summary>
    public const string SelectorScheme = "hms";

    /// <summary>Where a token with an unknown or missing issuer goes.</summary>
    public const string RefuseScheme = "hms-refuse";

    public static string SchemeFor(string providerKey) => "provider-" + providerKey;

    public static IServiceCollection AddHmsAuthentication(this IServiceCollection services,
        IConfiguration configuration, IHostEnvironment environment)
    {
        var keys = services.AddHmsSignInSettings(configuration, environment, requireAdminSecret: false);

        var authentication = services.AddAuthentication(SelectorScheme)
            .AddPolicyScheme(SelectorScheme, null, _ => { })
            .AddScheme<AuthenticationSchemeOptions, RefuseHandler>(RefuseScheme, _ => { });

        services.AddOptions<PolicySchemeOptions>(SelectorScheme)
            .Configure<IOptions<SignInSettings>>((options, settings) =>
                options.ForwardDefaultSelector = context => Select(context, settings.Value));

        foreach (var key in keys)
        {
            authentication.AddJwtBearer(SchemeFor(key), _ => { });
            services.AddOptions<JwtBearerOptions>(SchemeFor(key))
                .Configure<IOptions<SignInSettings>>((options, settings) =>
                    Configure(options, key, settings.Value.Providers[key], environment.IsDevelopment()));
        }

        var signedIn = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        services.AddAuthorizationBuilder()
            .AddPolicy(AuthPolicies.SignedIn, signedIn)
            .AddPolicy(AuthPolicies.Guest, policy => policy
                .RequireAuthenticatedUser()
                .RequireClaim(AccountClaims.UserId)
                .RequireRole(AppRoles.User, AppRoles.Developer))
            .SetFallbackPolicy(signedIn);
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, UnmatchedRequestResultHandler>();

        return services;
    }

    private static string Select(HttpContext context, SignInSettings settings)
    {
        const string Bearer = "Bearer ";
        var header = context.Request.Headers.Authorization.ToString();
        if (!header.StartsWith(Bearer, StringComparison.OrdinalIgnoreCase))
            return RefuseScheme;

        string issuer;
        try
        {
            issuer = new JsonWebToken(header[Bearer.Length..].Trim()).Issuer;
        }
        catch (ArgumentException)
        {
            // Not a JWT. The token itself is never logged.
            return RefuseScheme;
        }

        foreach (var (key, provider) in settings.Providers)
        {
            if (string.Equals(provider.Authority, issuer, StringComparison.Ordinal))
                return SchemeFor(key);
        }

        return RefuseScheme;
    }

    private static void Configure(JwtBearerOptions options, string key, ProviderSettings provider, bool development)
    {
        options.MetadataAddress = provider.EffectiveMetadataAddress;
        options.RequireHttpsMetadata = !development;
        options.MapInboundClaims = false;
        options.Audience = provider.Audience;
        options.BackchannelTimeout = TimeSpan.FromSeconds(10);
        options.TokenValidationParameters.ValidIssuer = provider.Authority;
        options.TokenValidationParameters.ValidateIssuer = true;
        options.TokenValidationParameters.ValidateAudience = true;
        options.TokenValidationParameters.ValidateLifetime = true;
        options.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(30);

        const string Validated = "hms.token-validated";
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                context.HttpContext.Items[Validated] = true;
                try
                {
                    context.Principal = await context.HttpContext.RequestServices.WithAccountAsync(key,
                        context.Principal!, context.HttpContext.RequestAborted);
                }
                catch (AppException exception)
                {
                    // For example a token without a subject.
                    context.Fail(exception.Message);
                }
            },
            OnAuthenticationFailed = context =>
            {
                // A token that could not be checked, for instance because the provider is unreachable, is refused.
                // Anonymous endpoints keep working. A failure after validation, such as the database, stays a 500.
                if (!context.HttpContext.Items.ContainsKey(Validated))
                {
                    context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger(typeof(AuthExtensions))
                        .LogInformation("A token of {Provider} was refused: {Reason}", key,
                            context.Exception.GetType().Name);
                    context.Fail("The token was refused.");
                }

                return Task.CompletedTask;
            },
        };
    }

    /// <summary>Never authenticates; challenges like a bearer scheme.</summary>
    private sealed class RefuseHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(AuthenticateResult.NoResult());

        protected override Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            Response.Headers.Append(HeaderNames.WWWAuthenticate, "Bearer");
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// The fallback policy protects endpoints, not addresses: a request that matched no endpoint goes on and ends as
    /// "not found" (AC-ID-07). Every endpoint, including the method-not-allowed one of routing, is still checked.
    /// </summary>
    private sealed class UnmatchedRequestResultHandler : IAuthorizationMiddlewareResultHandler
    {
        private readonly AuthorizationMiddlewareResultHandler _default = new();

        public Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy,
            PolicyAuthorizationResult authorizeResult) => context.GetEndpoint() is null
            ? next(context)
            : _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
