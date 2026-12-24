#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Business.Accounts;
using HotelManagementSystem.Hosting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace HotelManagementSystem.BlazorServer.Auth;

/// <summary>
/// <see cref="Valid"/>: the person stays signed in. <see cref="Ended"/>: the provider refused or the session is gone.
/// <see cref="Unavailable"/>: the tokens ran out and could not be renewed just now; a later attempt may succeed.
/// </summary>
public enum SessionStatus { Valid, Ended, Unavailable }

public sealed record SessionCheck(SessionStatus Status, ClaimsPrincipal? Principal = null);

/// <summary>
/// The one place that renews the tokens of an admin session, used by the cookie handler and by the circuit's
/// revalidation. One lock per session, so that parallel requests renew once.
/// </summary>
public sealed class SessionRefresher(
    ITicketStore tickets,
    IOptionsMonitor<OpenIdConnectOptions> providers,
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<SessionRefresher> logger)
{
    /// <summary>Renewal starts this long before the access token ends. Longer than the revalidation interval.</summary>
    public static readonly TimeSpan RenewBefore = TimeSpan.FromMinutes(2);

    private const string ExpiresAt = "expires_at";
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();

    public async Task<SessionCheck> EnsureFreshAsync(string sessionKey, CancellationToken cancellationToken)
    {
        var ticket = await tickets.RetrieveAsync(sessionKey);
        if (ticket is null)
            return Forget(sessionKey);

        if (ExpiresIn(ticket.Properties) > RenewBefore)
            return new SessionCheck(SessionStatus.Valid, ticket.Principal);

        var gate = _locks.GetOrAdd(sessionKey, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            // Another request may have renewed or ended the session meanwhile.
            ticket = await tickets.RetrieveAsync(sessionKey);
            if (ticket is null)
                return Forget(sessionKey);

            return ExpiresIn(ticket.Properties) > RenewBefore
                ? new SessionCheck(SessionStatus.Valid, ticket.Principal)
                : await RenewAsync(sessionKey, ticket, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<SessionCheck> RenewAsync(string sessionKey, AuthenticationTicket ticket,
        CancellationToken cancellationToken)
    {
        var providerKey = ticket.Principal.FindFirst(AccountClaims.Provider)?.Value;
        var refreshToken = ticket.Properties.GetTokenValue(OpenIdConnectParameterNames.RefreshToken);
        if (providerKey is null || refreshToken is null)
            return ExpiresIn(ticket.Properties) > TimeSpan.Zero
                ? new SessionCheck(SessionStatus.Valid, ticket.Principal)
                : await EndAsync(sessionKey);

        try
        {
            var options = providers.Get(AdminSession.SchemeFor(providerKey));
            var configuration = await options.ConfigurationManager!.GetConfigurationAsync(cancellationToken);

            using var request = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                [OpenIdConnectParameterNames.GrantType] = OpenIdConnectGrantTypes.RefreshToken,
                [OpenIdConnectParameterNames.RefreshToken] = refreshToken,
                [OpenIdConnectParameterNames.ClientId] = options.ClientId!,
                [OpenIdConnectParameterNames.ClientSecret] = options.ClientSecret!,
            });
            using var response = await options.Backchannel.PostAsync(configuration.TokenEndpoint, request,
                cancellationToken);

            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
            {
                logger.LogInformation("{Provider} refused to renew a session: status {Status}", providerKey,
                    (int)response.StatusCode);
                return await EndAsync(sessionKey);
            }

            response.EnsureSuccessStatusCode();
            var tokens = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken)
                ?? throw new JsonException("Empty token response.");
            if (string.IsNullOrEmpty(tokens.AccessToken) || tokens.ExpiresIn <= 0)
                throw new JsonException("Incomplete token response.");

            // Without a new identity token the roles could not be checked again (AC-ID-04).
            if (string.IsNullOrEmpty(tokens.IdToken))
            {
                logger.LogWarning("{Provider} renewed a session without an identity token", providerKey);
                return await EndAsync(sessionKey);
            }

            var parameters = options.TokenValidationParameters.Clone();
            parameters.ValidAudience = options.ClientId;
            parameters.IssuerSigningKeys = configuration.SigningKeys;
            var result = await new JsonWebTokenHandler { MapInboundClaims = false }
                .ValidateTokenAsync(tokens.IdToken, parameters);
            if (!result.IsValid
                || result.ClaimsIdentity.FindFirst("sub")?.Value != ticket.Principal.FindFirst("sub")?.Value)
            {
                logger.LogWarning("The renewed identity token of {Provider} was refused", providerKey);
                return await EndAsync(sessionKey);
            }

            await using var scope = scopes.CreateAsyncScope();
            var principal = await scope.ServiceProvider.WithAccountAsync(providerKey,
                new ClaimsPrincipal(result.ClaimsIdentity), cancellationToken);
            ((ClaimsIdentity)principal.Identity!).AddClaim(new Claim(AdminSession.SessionClaim, sessionKey));

            ticket.Properties.UpdateTokenValue(OpenIdConnectParameterNames.AccessToken, tokens.AccessToken);
            if (!string.IsNullOrEmpty(tokens.RefreshToken))
                ticket.Properties.UpdateTokenValue(OpenIdConnectParameterNames.RefreshToken, tokens.RefreshToken);
            ticket.Properties.UpdateTokenValue(OpenIdConnectParameterNames.IdToken, tokens.IdToken);
            ticket.Properties.UpdateTokenValue(ExpiresAt,
                time.GetUtcNow().AddSeconds(tokens.ExpiresIn).ToString("o", CultureInfo.InvariantCulture));

            await tickets.RenewAsync(sessionKey,
                new AuthenticationTicket(principal, ticket.Properties, ticket.AuthenticationScheme));
            return new SessionCheck(SessionStatus.Valid, principal);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Provider or database unreachable. The session lasts as long as the current access token.
            logger.LogWarning(exception, "Renewing a session of {Provider} failed", providerKey);
            return ExpiresIn(ticket.Properties) > TimeSpan.Zero
                ? new SessionCheck(SessionStatus.Valid, ticket.Principal)
                : new SessionCheck(SessionStatus.Unavailable);
        }
    }

    // Without an expiry the token is treated as already over.
    private TimeSpan ExpiresIn(AuthenticationProperties properties) =>
        DateTimeOffset.TryParse(properties.GetTokenValue(ExpiresAt), CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var expires)
            ? expires - time.GetUtcNow()
            : TimeSpan.Zero;

    private async Task<SessionCheck> EndAsync(string sessionKey)
    {
        await tickets.RemoveAsync(sessionKey);
        return Forget(sessionKey);
    }

    private SessionCheck Forget(string sessionKey)
    {
        _locks.TryRemove(sessionKey, out _);
        return new SessionCheck(SessionStatus.Ended);
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("id_token")] string? IdToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
