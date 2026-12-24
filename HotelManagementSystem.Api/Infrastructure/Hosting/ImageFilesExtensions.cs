#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Business.Images;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace HotelManagementSystem.Api.Infrastructure.Hosting;

public static class ImageFilesExtensions
{
    /// <summary>Cache-Control of an image: the name is random, so the file behind it never changes.</summary>
    public const string CacheControl = "public, max-age=31536000, immutable";

    /// <summary>
    /// Serves the images folder at <c>/images/{fileName}</c> (E17) for anyone, so it sits before authorization. Only
    /// JPEG and PNG files are served, with a fixed content type from the extension and never sniffed; anything else is a 404.
    /// </summary>
    public static IApplicationBuilder UseHmsImages(this WebApplication app)
    {
        var root = app.Services.GetRequiredService<IOptions<ImageStoreOptions>>().Value.Root;
        // The folder is a volume in Docker; locally it may not exist yet, and an absent folder serves nothing.
        IFileProvider files;
        try
        {
            Directory.CreateDirectory(root);
            files = new PhysicalFileProvider(root);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            files = new NullFileProvider();
        }

        var types = new FileExtensionContentTypeProvider(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".png"] = "image/png",
        });

        // Files sit directly in the folder; a name with a further segment, also in Windows form, is never one of ours.
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments(ImageStoreOptions.RequestPath, out var rest)
                && rest.Value is { Length: > 1 } name && name.AsSpan(1).IndexOfAny('/', '\\') >= 0)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await next();
        });

        return app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files,
            RequestPath = ImageStoreOptions.RequestPath,
            ContentTypeProvider = types,
            ServeUnknownFileTypes = false,
            OnPrepareResponse = context =>
            {
                var headers = context.Context.Response.Headers;
                headers.CacheControl = CacheControl;
                headers.XContentTypeOptions = "nosniff";
                // Nothing in an image may run or load anything if someone opens it directly.
                headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
            },
        });
    }
}
