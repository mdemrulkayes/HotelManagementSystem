using Microsoft.Extensions.DependencyInjection;

namespace Business.Images;

public static class ImagesServiceCollectionExtensions
{
    /// <summary>The host also binds and validates <see cref="ImageStoreOptions"/> and registers <c>TimeProvider</c> and the context factory.</summary>
    public static IServiceCollection AddImages(this IServiceCollection services) =>
        services.AddScoped<IImageStore, ImageStore>();
}
