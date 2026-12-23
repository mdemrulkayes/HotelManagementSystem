#nullable enable
using System;
using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace HotelManagementSystem.BlazorServer.Auth;

/// <summary>
/// Keeps the tickets, and so the tokens, on the server. The browser holds only the key. Tickets are stored serialized,
/// so no two requests share one object. A restart forgets them and people sign in again.
/// </summary>
public sealed class MemoryTicketStore(TimeProvider time) : ITicketStore
{
    private readonly ConcurrentDictionary<string, (byte[] Ticket, DateTimeOffset? Expires)> _tickets = new();

    public Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var key = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        (ticket.Principal.Identity as ClaimsIdentity)?.AddClaim(new Claim(AdminSession.SessionClaim, key));
        RemoveExpired();
        _tickets[key] = Entry(ticket);
        return Task.FromResult(key);
    }

    /// <summary>A removed session stays removed: renewing it does nothing.</summary>
    public Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        if (_tickets.TryGetValue(key, out var current))
            _tickets.TryUpdate(key, Entry(ticket), current);

        return Task.CompletedTask;
    }

    public Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        if (!_tickets.TryGetValue(key, out var entry))
            return Task.FromResult<AuthenticationTicket?>(null);

        if (entry.Expires <= time.GetUtcNow())
        {
            _tickets.TryRemove(key, out _);
            return Task.FromResult<AuthenticationTicket?>(null);
        }

        return Task.FromResult(TicketSerializer.Default.Deserialize(entry.Ticket));
    }

    public Task RemoveAsync(string key)
    {
        _tickets.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    private static (byte[], DateTimeOffset?) Entry(AuthenticationTicket ticket) =>
        (TicketSerializer.Default.Serialize(ticket), ticket.Properties.ExpiresUtc);

    private void RemoveExpired()
    {
        var now = time.GetUtcNow();
        foreach (var (key, entry) in _tickets)
        {
            if (entry.Expires <= now)
                _tickets.TryRemove(key, out _);
        }
    }
}
