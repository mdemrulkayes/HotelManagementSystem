using Blazored.LocalStorage;
using HotelManagementSystem.BlazorWasm.Auth;
using HotelManagementSystem.BlazorWasm.Core;
using HotelManagementSystem.BlazorWasm.Service;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace HotelManagementSystem.BlazorWasm;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebAssemblyHostBuilder.CreateDefault(args);
        builder.RootComponents.Add<App>("#app");
        builder.RootComponents.Add<HeadOutlet>("head::after");

        // appsettings.json is written when the container starts, so the address is only known at run time.
        var api = ApiSettings.FromConfiguration(builder.Configuration["Api:BaseAddress"]);
        builder.Services.AddSingleton(api);
        builder.Services.AddSingleton(TimeProvider.System);
        // Registers the HttpClient too: it adds the access token to calls to the API.
        await builder.AddHmsGuestAuthenticationAsync(api);
        builder.Services.AddScoped<ApiClient>();
        builder.Services.AddScoped<GuestAccount>();
        builder.Services.AddScoped(_ => new ProviderProbe(new HttpClient { Timeout = TimeSpan.FromSeconds(10) }));
        builder.Services.AddScoped<ICatalogService, CatalogService>();
        builder.Services.AddScoped<IBookingService, BookingService>();
        builder.Services.AddScoped<IReviewService, ReviewService>();
        builder.Services.AddSingleton(BookingPolling.Default);
        builder.Services.AddBlazoredLocalStorage();

        var host = builder.Build();

        await host.Services.GetRequiredService<GuestAccount>().Initialize();

        await host.RunAsync();
    }
}
