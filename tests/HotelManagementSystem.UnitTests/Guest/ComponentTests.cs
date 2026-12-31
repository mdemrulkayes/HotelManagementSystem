using System.ComponentModel.DataAnnotations;
using Bunit;
using HotelManagementSystem.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;

namespace HotelManagementSystem.UnitTests.Guest;

public class ComponentTests : BunitContext
{
    public ComponentTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private sealed class Model
    {
        [Required(ErrorMessage = "Name is required.")]
        public string Name { get; set; } = "";
    }

    [Fact]
    public void Button_WhileBusy_IsDisabledAndRelabelled()
    {
        var button = Render<Button>(p => p.Add(x => x.Label, "Save").Add(x => x.Busy, true)
            .Add(x => x.BusyLabel, "Saving...").Add(x => x.Variant, ButtonVariant.Danger)).Find("button");

        Assert.True(button.HasAttribute("disabled"));
        Assert.Equal("true", button.GetAttribute("aria-disabled"));
        Assert.Equal("Saving...", button.TextContent.Trim());
        Assert.Contains("btn-danger", button.ClassName);
    }

    [Fact]
    public void Field_LinksLabelHintAndValidationMessage()
    {
        var model = new Model();
        var context = new EditContext(model);
        context.EnableDataAnnotationsValidation(Services);
        var field = Render<CascadingValue<EditContext>>(p => p.Add(x => x.Value, context)
            .AddChildContent<Field>(f => f
                .Add(x => x.Label, "Name").Add(x => x.Id, "n").Add(x => x.Hint, "As on your ID")
                .Add(x => x.For, () => model.Name)
                .Add(x => x.ChildContent, input => builder =>
                {
                    builder.OpenElement(0, "input");
                    builder.AddMultipleAttributes(1, input.Attributes);
                    builder.CloseElement();
                })));
        Assert.Equal("n", field.Find("label").GetAttribute("for"));
        Assert.Equal("n-hint", field.Find("input").GetAttribute("aria-describedby"));
        Assert.False(field.Find("input").HasAttribute("aria-invalid"));

        field.InvokeAsync(() => context.ValidateAsync(Xunit.TestContext.Current.CancellationToken));

        Assert.Equal("true", field.Find("input").GetAttribute("aria-invalid"));
        Assert.Equal("n-hint n-error", field.Find("input").GetAttribute("aria-describedby"));
        Assert.Equal("Name is required.", field.Find("#n-error").TextContent.Trim());
    }

    [Fact]
    public void Banner_DangerIsAnAlert_AndOnlyDismissibleWhenAsked()
    {
        var danger = Render<Banner>(p => p.Add(x => x.Tone, Tone.Danger).Add(x => x.Text, "No").Add(x => x.ReferenceId, "abc"));
        Assert.Equal("alert", danger.Find(".banner").GetAttribute("role"));
        Assert.Equal("abc", danger.Find("code").TextContent);
        Assert.Empty(danger.FindAll("[aria-label=Dismiss]"));

        var dismissed = false;
        var success = Render<Banner>(p => p.Add(x => x.Tone, Tone.Success).Add(x => x.OnDismiss, () => dismissed = true));
        Assert.Equal("status", success.Find(".banner").GetAttribute("role"));
        success.Find("[aria-label=Dismiss]").Click();
        Assert.True(dismissed);
    }

    [Fact]
    public void Dialog_OpensModally_AndCannotBeCancelledWhileBusy()
    {
        var cancels = 0;
        var dialog = Render<Dialog>(p => p.Add(x => x.Title, "Delete room?").Add(x => x.ConfirmLabel, "Delete room")
            .Add(x => x.Open, true).Add(x => x.OnCancel, () => cancels++));
        Assert.Contains(JSInterop.Invocations, i => i.Identifier == "import");
        Assert.Equal(dialog.Find("h2").Id, dialog.Find("dialog").GetAttribute("aria-labelledby"));

        dialog.Find(".btn-secondary").Click();
        Assert.Equal(1, cancels);

        dialog.Render(p => p.Add(x => x.Busy, true));
        dialog.Find("dialog").TriggerEvent("oncancel", EventArgs.Empty);
        Assert.Equal(1, cancels);
        Assert.All(dialog.FindAll("button"), button => Assert.True(button.HasAttribute("disabled")));
    }

    [Fact]
    public void RoomImage_FallsBackForNoPhotoAndBrokenPhoto()
    {
        var none = Render<RoomImage>(p => p.Add(x => x.RoomName, "Sea View 2"));
        Assert.Equal("No photo of Sea View 2 yet", none.Find("[role=img]").GetAttribute("aria-label"));

        var broken = Render<RoomImage>(p => p.Add(x => x.RoomName, "Sea View 2").Add(x => x.Src, "http://x.test/a.jpg"));
        broken.Find("img").TriggerEvent("onerror", new Microsoft.AspNetCore.Components.Web.ErrorEventArgs());
        Assert.Single(broken.FindAll("[role=img]"));

        broken.Render(p => p.Add(x => x.Src, "http://x.test/b.jpg"));
        Assert.Single(broken.FindAll("img"));
    }

    [Fact]
    public void Gallery_WrapsAround_AndHidesControlsForOnePhoto()
    {
        var gallery = Render<Gallery>(p => p.Add(x => x.RoomName, "Sea View 2").Add(x => x.Images, ["a.jpg", "b.jpg"]));

        gallery.Find("[aria-label='Previous photo']").Click();
        Assert.Equal("Sea View 2, photo 2 of 2", gallery.Find(".arch img").GetAttribute("alt"));
        gallery.Find(".gallery").KeyDown("ArrowRight");
        Assert.Equal("Sea View 2, photo 1 of 2", gallery.Find(".arch img").GetAttribute("alt"));

        var single = Render<Gallery>(p => p.Add(x => x.RoomName, "Sea View 2").Add(x => x.Images, ["a.jpg"]));
        Assert.Empty(single.FindAll("button"));
    }

    [Fact]
    public void TextInput_ListensToTypingOnlyWhileInvalid()
    {
        var model = new Model();
        var context = new EditContext(model);
        context.EnableDataAnnotationsValidation(Services);
        var form = Render<CascadingValue<EditContext>>(p => p.Add(x => x.Value, context)
            .AddChildContent<TextInput>(i => i
                .Add(x => x.Value, model.Name)
                .Add(x => x.ValueChanged, value => model.Name = value ?? "")
                .Add(x => x.ValueExpression, () => model.Name)));
        Assert.Throws<MissingEventHandlerException>(() => form.Find("input").Input("A"));

        form.Find("input").Change("Bo");
        form.Find("input").Change("");
        form.Find("input").Input("Ann");

        Assert.Equal("Ann", model.Name);
        Assert.Empty(context.GetValidationMessages());
    }
}
