using System;
using System.Threading.Tasks;
using HotelManagementSystem.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.BlazorServer.Hosting;

/// <summary>Replaces the page with a generic message and a reference id that is also in the log.</summary>
public sealed class ReferencedErrorBoundary : ErrorBoundaryBase
{
    private string _referenceId = "";

    [Inject]
    private ILogger<ReferencedErrorBoundary> Logger { get; set; } = default!;

    protected override Task OnErrorAsync(Exception exception)
    {
        _referenceId = Failures.Report(Logger, exception, "rendering a page");
        return Task.CompletedTask;
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (CurrentException is null)
        {
            builder.AddContent(0, ChildContent);
            return;
        }

        builder.OpenElement(1, "main");
        builder.AddAttribute(2, "class", "admin-main");
        builder.OpenComponent<ErrorState>(3);
        builder.AddComponentParameter(4, nameof(ErrorState.Message), "Something went wrong. Reload the page.");
        builder.AddComponentParameter(5, nameof(ErrorState.ReferenceId), _referenceId);
        builder.CloseComponent();
        builder.CloseElement();
    }
}
