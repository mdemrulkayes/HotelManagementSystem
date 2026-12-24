#nullable enable
using System.IO;
using Business.Images;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.Hosting;

internal static class ImageExtensions
{
    /// <summary>
    /// Binds and validates the <c>Images</c> section for both hosts (<c>Images__Root</c>, <c>Images__PublicBaseUrl</c>)
    /// and registers the image store. A missing public address stops startup and names the setting, never its value.
    /// </summary>
    public static IServiceCollection AddHmsImages(this IServiceCollection services)
    {
        services.AddOptions<ImageStoreOptions>()
            .BindConfiguration(ImageStoreOptions.Section)
            .PostConfigure<IWebHostEnvironment>((options, environment) =>
                options.Root = Path.GetFullPath(
                    string.IsNullOrWhiteSpace(options.Root) ? ImageStoreOptions.DefaultRoot : options.Root,
                    environment.ContentRootPath))
            .Validate(o => ImageStoreOptions.IsHttpAddress(o.PublicBaseUrl),
                "Setting 'Images:PublicBaseUrl' is required and must be an http or https address.")
            .ValidateOnStart();

        return services.AddImages();
    }
}
