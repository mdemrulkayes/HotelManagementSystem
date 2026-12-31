using System;
using System.Globalization;
using System.Net;
using System.Text;

namespace Business.Shared.Emails;

/// <summary>
/// The words of the two booking emails (EM-01, EM-02, TX-01). Every value that came from a person or the catalogue is
/// encoded in the HTML and stripped of control characters in the text and the subject, so a hostile guest or room name
/// can neither add markup nor start a new header line.
/// </summary>
public static class EmailTexts
{
    public static EmailContent Confirmation(EmailFacts f) => Build(
        $"Booking {f.Reference} confirmed at {f.HotelName}",
        $"Your booking {f.Reference} is confirmed.",
        "Thank you for your booking. We look forward to welcoming you.", f, null);

    public static EmailContent Cancellation(EmailFacts f) => Build(
        $"Booking {f.Reference} cancelled",
        $"Your booking {f.Reference} has been cancelled.",
        null, f,
        f.RefundRequested
            ? $"A full refund of {Money(f.Total)} has been requested. It is returned to the card you paid with, and your bank may take a few days to show it."
            : "No payment was received for this booking, so there is nothing to refund.");

    private static EmailContent Build(string subject, string headline, string? intro, EmailFacts f, string? closing)
    {
        var rows = new (string Label, string Value)[]
        {
            ("Booking", f.Reference),
            ("Guest", Plain(f.GuestName)),
            ("Hotel", Plain(f.HotelName)),
            ("Room", Plain(f.RoomName)),
            ("Check-in", Date(f.CheckIn)),
            ("Check-out", Date(f.CheckOut)),
            ("Guests", f.Guests?.ToString(CultureInfo.InvariantCulture) ?? "Not recorded"),
            ("Subtotal", Money(f.Subtotal)),
            ($"Tax ({f.TaxPercent.ToString("0.##", CultureInfo.InvariantCulture)}%)", Money(f.Tax)),
            ("Total", Money(f.Total)),
        };

        var text = new StringBuilder().AppendLine(headline).AppendLine();
        if (intro is not null) text.AppendLine(intro).AppendLine();
        foreach (var (label, value) in rows) text.AppendLine($"{label}: {value}");
        if (closing is not null) text.AppendLine().AppendLine(closing);

        var html = new StringBuilder("<!DOCTYPE html><html><body>")
            .Append("<h1>").Append(Encode(headline)).Append("</h1>");
        if (intro is not null) html.Append("<p>").Append(Encode(intro)).Append("</p>");
        html.Append("<table>");
        foreach (var (label, value) in rows)
            html.Append("<tr><th align=\"left\">").Append(Encode(label)).Append("</th><td>").Append(Encode(value)).Append("</td></tr>");
        html.Append("</table>");
        if (closing is not null) html.Append("<p>").Append(Encode(closing)).Append("</p>");
        html.Append("</body></html>");

        return new EmailContent(Plain(subject), text.ToString(), html.ToString());
    }

    public static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture) + " USD";

    private static string Date(DateOnly date) => date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    /// <summary>One line without control characters (CR, LF, tab and the rest), trimmed.</summary>
    public static string Plain(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var builder = new StringBuilder(value.Length);
        foreach (var c in value)
            builder.Append(char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c);
        return builder.ToString().Trim();
    }
}
