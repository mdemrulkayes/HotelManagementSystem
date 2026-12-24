#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Business.Catalog;
using Business.Core;
using Business.Images;
using Business.Persistence;
using Business.Rooms;
using HotelManagementSystem.BlazorServer.Auth;
using HotelManagementSystem.BlazorServer.Data;
using HotelManagementSystem.BlazorServer.Hosting;
using HotelManagementSystem.BlazorServer.Services;
using HotelManagementSystem.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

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

        services.AddOptions<ImageOptions>()
            .BindConfiguration("")
            .PostConfigure<IConfiguration, IWebHostEnvironment>((options, configuration, environment) =>
            {
                var root = configuration["Images:Root"];
                options.Root = Path.GetFullPath(
                    string.IsNullOrWhiteSpace(root) ? Path.Combine("wwwroot", "RoomImages") : root,
                    environment.ContentRootPath);
            })
            .Validate(o => ImageOptions.IsHttpAddress(o.ImageUrl),
                "Setting 'ImageUrl' is required and must be an http or https address.")
            .ValidateOnStart();

        var keysPath = builder.Configuration["DataProtection:KeysPath"];
        if (!string.IsNullOrWhiteSpace(keysPath))
            services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keysPath));

        services.AddRazorComponents().AddInteractiveServerComponents();
        services.AddHmsAdminAuthentication(builder.Configuration, builder.Environment);

        services.AddHmsImages();
        services.AddCatalog();
        services.AddRooms();

        // The old repositories and image upload stay until the room pages of task 3.5 replace them.
        services.AddScoped<IHotelRepository, HotelRepository>();
        services.AddScoped<IHotelImagesRepository, HotelImagesRepository>();
        services.AddScoped<IFileUpload, FileUpload>();
        services.AddScoped<Notices>();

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
        UseRoomImages(app);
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

    // Room images are uploaded at run time, which MapStaticAssets does not serve. Only image types are served.
    private static void UseRoomImages(WebApplication app)
    {
        var root = app.Services.GetRequiredService<IOptions<ImageOptions>>().Value.Root;
        Directory.CreateDirectory(root);

        var types = new FileExtensionContentTypeProvider(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".png"] = "image/png",
        });
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(root),
            RequestPath = ImageOptions.RequestPath,
            ContentTypeProvider = types,
            OnPrepareResponse = context => context.Context.Response.Headers.XContentTypeOptions = "nosniff",
        });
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
