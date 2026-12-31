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
        AddKey(ticket, key);
        RemoveExpired();
        _tickets[key] = Entry(ticket);
        return Task.FromResult(key);
    }

    /// <summary>
    /// A removed session stays removed: renewing it does nothing. The cookie handler also calls this for a new sign-in
    /// while a session is live, with a ticket that does not know its key yet. A key never passes to another person
    /// (session fixation): that ends the session. <see cref="SignInSession"/> gives such a sign-in a new key.
    /// </summary>
    public Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        if (!_tickets.TryGetValue(key, out var current))
            return Task.CompletedTask;

        if (!SignInSession.SamePerson(TicketSerializer.Default.Deserialize(current.Ticket)?.Principal, ticket.Principal))
        {
            _tickets.TryRemove(key, out _);
            return Task.CompletedTask;
        }

        if (!ticket.Principal.HasClaim(c => c.Type == AdminSession.SessionClaim))
            AddKey(ticket, key);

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

    private static void AddKey(AuthenticationTicket ticket, string key) =>
        (ticket.Principal.Identity as ClaimsIdentity)?.AddClaim(new Claim(AdminSession.SessionClaim, key));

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
