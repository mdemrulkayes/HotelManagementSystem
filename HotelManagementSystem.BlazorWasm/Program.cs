using Blazored.LocalStorage;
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
        builder.Services.AddScoped(_ => new HttpClient { BaseAddress = api.BaseAddress, Timeout = TimeSpan.FromSeconds(30) });
        builder.Services.AddScoped<ApiClient>();
        builder.Services.AddScoped<IAuthenticationService, AuthenticationService>();
        builder.Services.AddScoped<IHotelRoomService, HotelRoomService>();
        builder.Services.AddScoped<IStripePaymentService, StripePaymentService>();
        builder.Services.AddBlazoredLocalStorage();

        var host = builder.Build();

        await host.Services.GetRequiredService<IAuthenticationService>().Initialize();

        await host.RunAsync();
    }
}
