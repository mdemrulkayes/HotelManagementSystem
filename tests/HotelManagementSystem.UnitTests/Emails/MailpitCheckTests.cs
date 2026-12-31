using HotelManagementSystem.Api.Infrastructure.Email;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Net.Http.Json;
using System.Text.Json;

namespace HotelManagementSystem.UnitTests.Emails;

/// <summary>
/// A manual check against the shared Mailpit of the Infrastructure repository. It runs only when
/// <c>HMS_TEST_MAILPIT</c> holds <c>host:smtpPort:apiPort</c> (for example <c>localhost:1025:8025</c>), sends to an
/// address ending in <c>.invalid</c> and removes its own message again.
/// </summary>
public sealed class MailpitCheckTests
{
    [Fact]
    public async Task The_real_sender_delivers_a_message_to_mailpit_and_it_arrives_encoded()
    {
        var setting = Environment.GetEnvironmentVariable("HMS_TEST_MAILPIT");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(setting), "HMS_TEST_MAILPIT is not set.");
        var parts = setting!.Split(':');
        var token = TestContext.Current.CancellationToken;
        var recipient = $"guest-{Guid.NewGuid():N}@example.invalid";
        var sender = new SmtpEmailSender(Options.Create(new EmailOptions
        {
            Host = parts[0], Port = int.Parse(parts[1]), Security = EmailSecurity.None, FromAddress = "no-reply@hms.localhost",
        }), NullLogger<SmtpEmailSender>.Instance);
        var mail = global::Business.Shared.Emails.EmailTexts.Confirmation(new global::Business.Shared.Emails.EmailFacts("HB-000001", "<b>Ann</b>", "Grand", "Sea view",
            new DateOnly(2027, 1, 12), new DateOnly(2027, 1, 15), 2, 100m, 10m, 10m, 110m, false));

        await sender.SendAsync(new EmailMessage(recipient, mail.Subject, mail.Html, mail.Text), token);

        using var http = new HttpClient { BaseAddress = new Uri($"http://{parts[0]}:{parts[2]}/") };
        var found = await http.GetFromJsonAsync<JsonElement>($"api/v1/search?query={Uri.EscapeDataString("to:" + recipient)}", token);
        Assert.Equal(1, found.GetProperty("messages_count").GetInt32());
        var id = found.GetProperty("messages")[0].GetProperty("ID").GetString();
        var detail = await http.GetFromJsonAsync<JsonElement>($"api/v1/message/{id}", token);
        Assert.Contains("&lt;b&gt;Ann&lt;/b&gt;", detail.GetProperty("HTML").GetString());
        Assert.Contains("HB-000001", detail.GetProperty("Text").GetString());

        using var delete = new HttpRequestMessage(HttpMethod.Delete, "api/v1/messages")
        {
            Content = JsonContent.Create(new { IDs = new[] { id } }),
        };
        (await http.SendAsync(delete, token)).EnsureSuccessStatusCode();
    }
}
