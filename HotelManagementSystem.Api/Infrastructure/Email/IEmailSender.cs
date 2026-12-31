#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

namespace HotelManagementSystem.Api.Infrastructure.Email;

public sealed record EmailMessage(string To, string Subject, string HtmlBody, string? TextBody = null);

public interface IEmailSender
{
    /// <summary>False when no mail host is configured.</summary>
    bool IsEnabled { get; }

    /// <returns>False when email is off and nothing was sent.</returns>
    /// <exception cref="EmailDeliveryException">The message was not confirmed as accepted by the mail server.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>Carries no address, no server reply and no inner exception, so it is safe to log.</summary>
public sealed class EmailDeliveryException : Exception
{
    public EmailDeliveryException(string message, bool permanent = false) : base(message) => Permanent = permanent;

    /// <summary>The server or the address refused the message for good, so a repeat cannot help.</summary>
    public bool Permanent { get; }
}
