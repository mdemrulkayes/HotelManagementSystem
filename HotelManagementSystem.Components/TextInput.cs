using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Rendering;

namespace HotelManagementSystem.Components;

/// <summary>
/// <see cref="InputText"/> that re-checks on every keystroke while it shows an error. With change-on-blur alone, the
/// error disappears as the submit button is being pressed, the button moves and the click is lost.
/// </summary>
public class TextInput : InputText
{
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        var invalid = EditContext?.GetValidationMessages(FieldIdentifier).Any() == true;

        builder.OpenElement(0, "input");
        builder.AddMultipleAttributes(1, AdditionalAttributes);
        if (!string.IsNullOrEmpty(NameAttributeValue))
            builder.AddAttribute(2, "name", NameAttributeValue);
        if (!string.IsNullOrEmpty(CssClass))
            builder.AddAttribute(3, "class", CssClass);
        builder.AddAttribute(4, "value", CurrentValueAsString);
        builder.AddAttribute(5, invalid ? "oninput" : "onchange",
            EventCallback.Factory.CreateBinder<string?>(this, value => CurrentValueAsString = value, CurrentValueAsString));
        builder.SetUpdatesAttributeName("value");
        builder.AddElementReferenceCapture(6, element => Element = element);
        builder.CloseElement();
    }
}
