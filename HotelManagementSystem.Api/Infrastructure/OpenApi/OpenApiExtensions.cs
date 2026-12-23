#nullable enable
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace HotelManagementSystem.Api.Infrastructure.OpenApi;

public static class OpenApiExtensions
{
    public static IServiceCollection AddHmsOpenApi(this IServiceCollection services) =>
        services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "Hotel Management System";
            return Task.CompletedTask;
        }));

    /// <summary>The document and the reference page exist in Development or when <c>OpenApi:Enabled</c> is true.</summary>
    public static WebApplication MapHmsOpenApi(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment() && !app.Configuration.GetValue<bool>("OpenApi:Enabled"))
            return app;

        app.MapOpenApi().AllowAnonymous();
        app.UseSwaggerUI(options => options.SwaggerEndpoint("/openapi/v1.json", "Hotel Management System"));
        app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription()
            .AllowAnonymous();
        return app;
    }
}
