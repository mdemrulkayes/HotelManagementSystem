using Business.Catalog;
using Business.Images;
using Business.Rooms;
using Bunit;
using Bunit.JSInterop;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace HotelManagementSystem.UnitTests.Admin;

/// <summary>An admin page rendered with fake services, as the signed-in person of <see cref="State"/>.</summary>
public abstract class AdminTestBase : BunitContext
{
    private const string Script = "./_content/HotelManagementSystem.Components/js/hms.js";

    internal FakeState State { get; } = new();
    internal FakeRoomAdmin Rooms { get; } = new();
    internal FakeHotelAdmin Hotels { get; } = new();
    internal FakeCatalogAdmin Catalog { get; } = new();
    internal FakeImageStore Images { get; } = new();

    private readonly BunitJSModuleInterop _module;

    protected AdminTestBase()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _module = JSInterop.SetupModule(Script);
        _module.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<AuthenticationStateProvider>(State);
        Services.AddCascadingAuthenticationState();
        Services.AddSingleton<IRoomAdminService>(Rooms);
        Services.AddSingleton<IHotelAdminService>(Hotels);
        Services.AddSingleton<ICatalogAdminService>(Catalog);
        Services.AddSingleton<IImageStore>(Images);
        Services.AddSingleton<Notices>();
        Services.AddScoped<Focus>();
    }

    protected NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    protected static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    /// <summary>The ids that the page moved focus to.</summary>
    protected IReadOnlyList<string?> Focused => _module.Invocations["focusById"].Select(i => i.Arguments[0] as string).ToList();
}
