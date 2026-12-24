#nullable enable
using System;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Business.Bookings;
using Business.Catalog;
using Business.Rooms;
using HotelManagementSystem.Api.Controllers;
using HotelManagementSystem.Api.Extension;
using HotelManagementSystem.Api.Infrastructure.Auth;
using HotelManagementSystem.Api.Infrastructure.Email;
using HotelManagementSystem.Api.Infrastructure.Errors;
using HotelManagementSystem.Api.Infrastructure.Hosting;
using HotelManagementSystem.Api.Infrastructure.OpenApi;
using HotelManagementSystem.Api.Infrastructure.Payments;
using HotelManagementSystem.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Stripe;

namespace HotelManagementSystem.Api;

public class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Contains(HealthCheckCommand.Switch))
            return await HealthCheckCommand.RunAsync();

        if (args.Contains(SetupCommand.Switch))
            return await SetupCommand.RunAsync(args);

        var app = Build(args);
        await app.RunAsync();
        return 0;
    }

    private static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.AddHmsJsonConsole();

        var services = builder.Services;
        services.AddSingleton(TimeProvider.System);
        services.AddHmsDatabase();
        services.RegisterServices();
        services.AddHmsAuthentication(builder.Configuration, builder.Environment);
        services.AddHmsImages();
        services.AddCatalog();
        services.AddRooms();
        services.AddBookings();
        services.AddBookingLifecycle();
        services.AddHmsPayments();
        services.AddScoped<ICheckoutSessionReader, StripeCheckoutSessionReader>();
        services.AddHmsCors();
        services.AddHmsEmail();
        services.AddHmsErrorHandling();
        services.AddHmsHealthChecks();
        services.AddHmsOpenApi();
        services.AddRouting(options => options.LowercaseUrls = true);
        services.AddControllers(options =>
                // Validation errors use the JSON field names.
                options.ModelMetadataDetailsProviders.Add(new SystemTextJsonValidationMetadataProvider()))
            // Parser messages name internal types and must not reach the caller.
            .AddJsonOptions(options => options.AllowInputFormatterExceptionMessages = false);

        services.AddOptions<GuestSiteOptions>()
            .BindConfiguration("")
            .Validate(o => Uri.TryCreate(o.WasmUrl, UriKind.Absolute, out _),
                "Setting 'WasmUrl' is required and must be an absolute address.")
            .ValidateOnStart();

        var app = builder.Build();

        // Without a key the app still starts and only checkout fails.
        var stripeKey = app.Configuration["Stripe:ApiKey"];
        if (!string.IsNullOrWhiteSpace(stripeKey))
            StripeConfiguration.StripeClient = new StripeClient(stripeKey, httpClient: new SystemNetHttpClient(
                new HttpClient { Timeout = TimeSpan.FromSeconds(10) }, maxNetworkRetries: 1));

        app.UseReferenceId();
        app.UseExceptionHandler();
        app.UseStatusCodePages();

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
            // The container health check uses plain HTTP.
            app.UseWhen(context => !context.Request.Path.StartsWithSegments("/health"),
                branch => branch.UseHttpsRedirection());
        }

        // Images are public and need neither a token nor CORS, so they are answered before routing.
        app.UseHmsImages();

        app.UseRouting();
        app.UseCors(CorsExtensions.GuestPolicy);
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapHmsOpenApi();
        app.MapHmsHealthChecks();
        app.MapControllers();

        return app;
    }

    /// <summary>The guest site address used in account emails.</summary>
    private sealed class GuestSiteOptions
    {
        public string? WasmUrl { get; set; }
    }
}
