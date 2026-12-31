using HotelManagementSystem.Api.Infrastructure.Email;

namespace HotelManagementSystem.UnitTests.Emails;

/// <summary>A mail sender that exists only in the tests: records what it is given and fails when told to.</summary>
internal sealed class CapturingEmailSender : IEmailSender
{
    private readonly object _lock = new();
    private readonly List<EmailMessage> _sent = [];

    public bool IsEnabled { get; set; } = true;

    /// <summary>Called for every message before it counts as sent. May throw, or wait to hold the send open.</summary>
    public Func<EmailMessage, Task>? Behaviour { get; set; }

    public int Calls { get; private set; }

    public IReadOnlyList<EmailMessage> Sent
    {
        get
        {
            lock (_lock) return _sent.ToList();
        }
    }

    public async Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        lock (_lock) Calls++;
        if (!IsEnabled) return false;
        if (Behaviour is not null) await Behaviour(message);
        lock (_lock) _sent.Add(message);
        return true;
    }
}
