#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace HotelManagementSystem.Api.Infrastructure.Email;

/// <summary>SMTP through MailKit, one connection per message. It never retries: a repeat can send twice.</summary>
public sealed class SmtpEmailSender : IEmailSender
{
    private readonly EmailOptions _options;
    private readonly ILogger<SmtpEmailSender> _logger;
    private readonly TimeSpan _timeout;

    public SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> logger)
        : this(options, logger, TimeSpan.FromSeconds(10))
    {
    }

    public SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> logger, TimeSpan timeout)
    {
        _options = options.Value;
        _logger = logger;
        _timeout = timeout;
    }

    public bool IsEnabled => _options.IsEnabled;

    public async Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        if (!IsEnabled)
        {
            _logger.LogWarning("Email is off because 'Email:Host' is not set. A message was not sent");
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_timeout);

        try
        {
            using var mail = Build(message);
            using var client = new SmtpClient();

            var security = _options.Security == EmailSecurity.None
                ? SecureSocketOptions.None
                : SecureSocketOptions.StartTls;
            await client.ConnectAsync(_options.Host!, _options.Port, security, limit.Token);

            if (!string.IsNullOrEmpty(_options.Username))
                await client.AuthenticateAsync(_options.Username, _options.Password!, limit.Token);

            await client.SendAsync(new SmtpSendRequest(mail), limit.Token);
            await DisconnectAsync(client, limit.Token);
            return true;
        }
        catch (Exception exception)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var reason = limit.IsCancellationRequested ? "timed out" : exception.GetType().Name;
            var permanent = exception is ParseException or FormatException;
            if (exception is SmtpCommandException command)
            {
                reason += $", SMTP status {(int)command.StatusCode}";
                permanent = (int)command.StatusCode >= 500;
            }

            throw new EmailDeliveryException($"Email delivery failed ({reason}).", permanent);
        }
    }

    private MimeMessage Build(EmailMessage message)
    {
        var mail = new MimeMessage { Subject = message.Subject };
        mail.From.Add(new MailboxAddress(_options.FromName, _options.FromAddress!));
        mail.To.Add(MailboxAddress.Parse(message.To));
        mail.Body = new BodyBuilder { HtmlBody = message.HtmlBody, TextBody = message.TextBody }.ToMessageBody();
        return mail;
    }

    private async Task DisconnectAsync(SmtpClient client, CancellationToken cancellationToken)
    {
        try
        {
            await client.DisconnectAsync(true, cancellationToken);
        }
        catch (Exception exception)
        {
            // The server already accepted the message, so this is not a delivery failure.
            _logger.LogDebug("Closing the SMTP connection failed ({Reason})", exception.GetType().Name);
        }
    }
}
