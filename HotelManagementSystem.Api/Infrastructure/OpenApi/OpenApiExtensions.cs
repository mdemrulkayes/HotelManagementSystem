#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HotelManagementSystem.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;

namespace HotelManagementSystem.Api.Infrastructure.OpenApi;

public static class OpenApiExtensions
{
    public static IServiceCollection AddHmsOpenApi(this IServiceCollection services) =>
        services.AddOpenApi(options =>
        {
            // Swagger UI offers no sign-in for a 3.2 document.
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
            options.AddDocumentTransformer((document, context, _) =>
            {
                document.Info.Title = "Hotel Management System";
                AddSignIn(document, context.ApplicationServices.GetRequiredService<IOptions<SignInSettings>>().Value);
                return Task.CompletedTask;
            });
        });

    // Trial calls sign in at the provider (authorization code with PKCE), from the public issuer address.
    private static void AddSignIn(OpenApiDocument document, SignInSettings settings)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Security ??= [];
        foreach (var (key, provider) in settings.Providers)
        {
            document.Components.SecuritySchemes[key] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.OpenIdConnect,
                Description = provider.DisplayName,
                OpenIdConnectUrl = new Uri(provider.Authority.TrimEnd('/') + "/.well-known/openid-configuration"),
            };
            document.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(key, document)] = [],
            });
        }
    }

    /// <summary>The document and the reference page exist in Development or when <c>OpenApi:Enabled</c> is true.</summary>
    public static WebApplication MapHmsOpenApi(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment() && !app.Configuration.GetValue<bool>("OpenApi:Enabled"))
            return app;

        app.MapOpenApi().AllowAnonymous();
        var providers = app.Services.GetRequiredService<IOptions<SignInSettings>>();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/openapi/v1.json", "Hotel Management System");
            // The public client of the first provider; another one can be typed into the dialog.
            options.OAuthClientId(providers.Value.Providers.Values.FirstOrDefault()?.GuestClientId ?? "");
            options.OAuthUsePkce();
        });
        app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription()
            .AllowAnonymous();
        return app;
    }
}
