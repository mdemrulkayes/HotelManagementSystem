using HotelManagementSystem.Api.Infrastructure.Email;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.UnitTests.Platform;

public sealed class SmtpEmailSenderTests
{
    private const string Recipient = "guest@example.test";

    private static readonly EmailMessage Message = new(Recipient, "Subject line", "<p>Body text</p>");

    private static SmtpEmailSender Sender(int port, TimeSpan? timeout = null, string? host = "127.0.0.1") => new(
        Options.Create(new EmailOptions
        {
            Host = host,
            Port = port,
            Security = EmailSecurity.None,
            FromAddress = "no-reply@example.test",
        }),
        NullLogger<SmtpEmailSender>.Instance,
        timeout ?? TimeSpan.FromSeconds(10));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sends_the_message_to_the_server()
    {
        await using var server = new FakeSmtpServer();

        Assert.True(await Sender(server.Port).SendAsync(Message, Token));

        Assert.Contains("Subject: Subject line", server.Received.ToString());
        Assert.Contains("Body text", server.Received.ToString());
    }

    [Fact]
    public async Task Returns_false_when_no_host_is_configured()
    {
        Assert.False(await Sender(25, host: "").SendAsync(Message, Token));
    }

    [Fact]
    public async Task A_refused_recipient_fails_without_naming_the_address()
    {
        await using var server = new FakeSmtpServer(rejectRecipient: true);

        var failure = await Assert.ThrowsAsync<EmailDeliveryException>(
            () => Sender(server.Port).SendAsync(Message, Token));

        Assert.Contains("SMTP status 550", failure.Message);
        Assert.DoesNotContain(Recipient, failure.ToString());
        Assert.Null(failure.InnerException);
    }

    [Fact]
    public async Task A_server_that_does_not_answer_times_out()
    {
        await using var server = new FakeSmtpServer(silent: true);

        var failure = await Assert.ThrowsAsync<EmailDeliveryException>(
            () => Sender(server.Port, TimeSpan.FromMilliseconds(300)).SendAsync(Message, Token));

        Assert.Contains("timed out", failure.Message);
    }

    [Fact]
    public async Task Cancellation_by_the_caller_is_not_reported_as_a_delivery_failure()
    {
        await using var server = new FakeSmtpServer(silent: true);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        cancel.CancelAfter(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Sender(server.Port).SendAsync(Message, cancel.Token));
    }

    [Fact]
    public async Task An_unusable_address_is_a_delivery_failure()
    {
        var failure = await Assert.ThrowsAsync<EmailDeliveryException>(
            () => Sender(25).SendAsync(Message with { To = "not an address <" }, Token));

        Assert.DoesNotContain("not an address", failure.Message);
    }
}
