using Business.Shared.Emails;

namespace HotelManagementSystem.UnitTests.Emails;

/// <summary>The words of the two emails (EM-01, EM-02, TX-01).</summary>
public sealed class EmailTextsTests
{
    private static EmailFacts Facts(string guest = "Ann Guest", string hotel = "Grand", string room = "Sea view", bool refund = true) => new(
        "HB-000042", guest, hotel, room, new DateOnly(2027, 1, 12), new DateOnly(2027, 1, 15), 2, 361.50m, 10m, 36.15m, 397.65m, refund);

    [Fact]
    public void A_confirmation_names_hotel_room_dates_and_all_amounts_in_both_forms()
    {
        var mail = EmailTexts.Confirmation(Facts());

        Assert.Equal("Booking HB-000042 confirmed at Grand", mail.Subject);
        foreach (var part in new[] { "HB-000042", "Grand", "Sea view", "12 Jan 2027", "15 Jan 2027", "361.50 USD", "Tax (10%): 36.15 USD", "397.65 USD" })
            Assert.Contains(part, mail.Text);
        Assert.Contains("<td>397.65 USD</td>", mail.Html);
        Assert.Contains("<td>Sea view</td>", mail.Html);
    }

    [Fact]
    public void A_cancellation_with_a_refund_states_the_amount_and_one_without_says_there_is_nothing_to_refund()
    {
        var paid = EmailTexts.Cancellation(Facts(refund: true));
        var free = EmailTexts.Cancellation(Facts(refund: false));

        Assert.Equal("Booking HB-000042 cancelled", paid.Subject);
        Assert.Contains("A full refund of 397.65 USD has been requested", paid.Text);
        Assert.Contains("A full refund of 397.65 USD has been requested", paid.Html);
        Assert.Contains("nothing to refund", free.Text);
        Assert.DoesNotContain("full refund", free.Text);
    }

    [Fact]
    public void A_zero_percent_hotel_shows_zero_tax_and_a_migrated_booking_without_guests_says_so()
    {
        var mail = EmailTexts.Confirmation(Facts() with { TaxPercent = 0, Tax = 0, Total = 361.50m, Guests = null });

        Assert.Contains("Tax (0%): 0.00 USD", mail.Text);
        Assert.Contains("Guests: Not recorded", mail.Text);
    }

    [Fact]
    public void Hostile_values_are_encoded_in_the_html_and_cannot_break_the_subject_or_add_text_lines()
    {
        const string guest = "<script>alert('x')</script> & \"Bob\"";
        var mail = EmailTexts.Confirmation(Facts(guest, "Grand\r\nBcc: evil@example.test", "<img src=x onerror=1>\nRoom"));

        Assert.DoesNotContain("<script>", mail.Html);
        Assert.DoesNotContain("<img", mail.Html);
        Assert.Contains("&lt;script&gt;alert(&#39;x&#39;)&lt;/script&gt; &amp; &quot;Bob&quot;", mail.Html);
        Assert.DoesNotContain('\r', mail.Subject);
        Assert.DoesNotContain('\n', mail.Subject);
        Assert.DoesNotContain(mail.Text.Split('\n'), line => line.StartsWith("Bcc:", StringComparison.Ordinal));
        Assert.Contains("Hotel: Grand  Bcc: evil@example.test", mail.Text);
    }
}
