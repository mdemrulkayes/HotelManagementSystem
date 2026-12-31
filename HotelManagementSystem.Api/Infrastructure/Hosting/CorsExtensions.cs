#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HotelManagementSystem.Hosting;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.Api.Infrastructure.Hosting;

public sealed class GuestCorsOptions
{
    public const string Section = "Cors";

    /// <summary>Guest site origins, separated by ';' or ','.</summary>
    public string GuestOrigins { get; set; } = "";

    public IReadOnlyList<string> Entries() =>
        GuestOrigins.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>An origin is scheme, host and port only. Wildcards are refused.</summary>
    public static bool IsOrigin(string value) =>
        !value.Contains('*')
        && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.PathAndQuery == "/"
        && uri.UserInfo.Length == 0
        && uri.Fragment.Length == 0;
}

public static class CorsExtensions
{
    public const string GuestPolicy = "guest";

    public static IServiceCollection AddHmsCors(this IServiceCollection services)
    {
        services.AddOptions<GuestCorsOptions>()
            .BindConfiguration(GuestCorsOptions.Section)
            .Validate(o => o.Entries().Count > 0, "Setting 'Cors:GuestOrigins' is required.")
            .Validate(o => o.Entries().All(GuestCorsOptions.IsOrigin),
                "Setting 'Cors:GuestOrigins' must list origins such as http://host:port, without paths or wildcards.")
            .ValidateOnStart();

        services.AddCors();
        services.AddOptions<CorsOptions>().Configure<IOptions<GuestCorsOptions>>((cors, guest) =>
            cors.AddPolicy(GuestPolicy, policy => policy
                .WithOrigins(guest.Value.Entries().Select(o => o.TrimEnd('/')).ToArray())
                .AllowAnyHeader()
                .AllowAnyMethod()
                .WithExposedHeaders(ReferenceId.Header)));

        return services;
    }
}
