#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Business.Bookings;
using Business.Catalog;
using Business.Dashboard;
using Business.Images;
using Business.Reviews;
using Business.Rooms;
using HotelManagementSystem.BlazorServer.Auth;
using HotelManagementSystem.BlazorServer.Hosting;
using HotelManagementSystem.BlazorServer.Services;
using HotelManagementSystem.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.BlazorServer;

public class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Contains(HealthCheckCommand.Switch))
            return await HealthCheckCommand.RunAsync();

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
        services.AddHmsHealthChecks();
        services.AddExceptionHandler<AdminExceptionHandler>();
        services.AddProblemDetails();

        var keysPath = builder.Configuration["DataProtection:KeysPath"];
        if (!string.IsNullOrWhiteSpace(keysPath))
            services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keysPath));

        services.AddRazorComponents().AddInteractiveServerComponents();
        services.AddHmsAdminAuthentication(builder.Configuration, builder.Environment);

        services.AddHmsImages();
        services.AddCatalog();
        services.AddRooms();
        services.AddDashboard();
        services.AddBookingLifecycle();
        services.AddReviews();

        services.AddScoped<Notices>();
        services.AddScoped<Focus>();

        var app = builder.Build();

        // Files that no room refers to and that are a day old come from uploads whose room was never saved (architecture 7).
        app.Lifetime.ApplicationStarted.Register(() => _ = RemoveUnusedImagesAsync(app));

        app.UseReferenceId();
        app.UseExceptionHandler();

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
            // The container health check uses plain HTTP.
            app.UseWhen(context => !context.Request.Path.StartsWithSegments("/health"),
                branch => branch.UseHttpsRedirection());
        }

        app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();

        app.MapStaticAssets();
        app.MapHmsHealthChecks();
        app.MapHmsAdminAuthentication();
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

        return app;
    }

    private static async Task RemoveUnusedImagesAsync(WebApplication app)
    {
        try
        {
            using var scope = app.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IImageStore>()
                .DeleteUnusedAsync(TimeSpan.FromHours(24), app.Lifetime.ApplicationStopping);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The site works without it; the next start tries again.
            app.Logger.LogWarning(exception, "Unused room image files could not be removed");
        }
    }
}
