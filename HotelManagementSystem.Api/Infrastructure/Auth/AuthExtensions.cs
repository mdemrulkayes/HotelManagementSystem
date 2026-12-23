#nullable enable
using System;
using System.Text;
using DataAccess.Data;
using HotelManagementSystem.Api.Helpers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace HotelManagementSystem.Api.Infrastructure.Auth;

/// <summary>The password and token sign-in of the old application, unchanged. Slice 2 replaces it.</summary>
public static class AuthExtensions
{
    public static IServiceCollection AddHmsAuthentication(this IServiceCollection services)
    {
        services.AddOptions<AppSettings>()
            .BindConfiguration("AppSettings")
            .Validate(o => Encoding.UTF8.GetByteCount(o.SecretKey ?? "") >= 32,
                "Setting 'AppSettings:SecretKey' is required and must be at least 32 bytes.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.ValidIssuer), "Setting 'AppSettings:ValidIssuer' is required.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.ValidAudience),
                "Setting 'AppSettings:ValidAudience' is required.")
            .ValidateOnStart();

        services.AddIdentity<ApplicationUser, IdentityRole>()
            .AddEntityFrameworkStores<CoreDbContext>()
            .AddDefaultTokenProviders();

        services.Configure<IdentityOptions>(options =>
        {
            options.Password.RequireDigit = true;
            options.Password.RequiredLength = 4;
            options.Password.RequireNonAlphanumeric = true;
            options.Password.RequireUppercase = true;
            options.Password.RequireLowercase = true;
        });

        services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer();

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<AppSettings>>((options, settings) =>
            {
                options.RequireHttpsMetadata = false;
                options.SaveToken = true;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.Value.SecretKey)),
                    ValidateAudience = true,
                    ValidateIssuer = true,
                    ValidAudience = settings.Value.ValidAudience,
                    ValidIssuer = settings.Value.ValidIssuer,
                    ClockSkew = TimeSpan.Zero,
                };
            });

        services.AddAuthorization();
        services.AddHostedService<RoleSeeder>();
        return services;
    }
}
