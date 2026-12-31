#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Business.Accounts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.Hosting;

/// <summary>What a host needs to talk to one provider of <c>Authentication:Providers</c> (architecture 4.3).</summary>
internal sealed class ProviderSettings
{
    public string DisplayName { get; set; } = "";
    public string Authority { get; set; } = "";
    public string? MetadataAddress { get; set; }
    public string Audience { get; set; } = "";
    public string GuestClientId { get; set; } = "";
    public string AdminClientId { get; set; } = "";
    public string? AdminClientSecret { get; set; }
    public string Scopes { get; set; } = "openid profile email";

    /// <summary>Scopes of the admin site when they differ, for example with <c>offline_access</c>.</summary>
    public string? AdminScopes { get; set; }

    public string RoleClaim { get; set; } = "";

    public string EffectiveAdminScopes => string.IsNullOrWhiteSpace(AdminScopes) ? Scopes : AdminScopes;

    public string EffectiveMetadataAddress => string.IsNullOrWhiteSpace(MetadataAddress)
        ? Authority.TrimEnd('/') + "/.well-known/openid-configuration"
        : MetadataAddress;
}

internal sealed class SignInSettings
{
    public Dictionary<string, ProviderSettings> Providers { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Stops startup on an unusable provider list. Messages name the setting and never its value.</summary>
internal sealed partial class SignInSettingsValidator(bool allowHttp, bool requireAdminSecret)
    : IValidateOptions<SignInSettings>
{
    private const string Section = "Authentication:Providers";

    public ValidateOptionsResult Validate(string? name, SignInSettings options)
    {
        var failures = new List<string>();
        if (options.Providers.Count == 0)
            failures.Add($"Setting '{Section}' is required: configure at least one sign-in provider.");

        foreach (var (key, provider) in options.Providers)
        {
            var prefix = $"{Section}:{key}:";

            // The key is part of scheme names and of the admin site's return paths.
            if (!KeyPattern().IsMatch(key))
                failures.Add($"A key under '{Section}' may hold only letters, digits, '-' and '_'.");

            Require(failures, prefix, nameof(provider.DisplayName), provider.DisplayName);
            Require(failures, prefix, nameof(provider.Authority), provider.Authority);
            Require(failures, prefix, nameof(provider.Audience), provider.Audience);
            Require(failures, prefix, nameof(provider.GuestClientId), provider.GuestClientId);
            Require(failures, prefix, nameof(provider.AdminClientId), provider.AdminClientId);
            Require(failures, prefix, nameof(provider.RoleClaim), provider.RoleClaim);
            if (requireAdminSecret)
                Require(failures, prefix, nameof(provider.AdminClientSecret), provider.AdminClientSecret);

            CheckAddress(failures, prefix + nameof(provider.Authority), provider.Authority);
            CheckAddress(failures, prefix + nameof(provider.MetadataAddress), provider.MetadataAddress);
        }

        // The issuer of a token chooses the provider, so two providers cannot share one.
        if (options.Providers.Values.Where(p => !string.IsNullOrWhiteSpace(p.Authority))
            .GroupBy(p => p.Authority, StringComparer.Ordinal).Any(g => g.Count() > 1))
            failures.Add($"Each provider under '{Section}' needs its own 'Authority'.");

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Require(List<string> failures, string prefix, string setting, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            failures.Add($"Setting '{prefix}{setting}' is required.");
    }

    private void CheckAddress(List<string> failures, string setting, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return;

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            failures.Add($"Setting '{setting}' must be an http or https address.");
        else if (uri.Scheme == Uri.UriSchemeHttp && !allowHttp)
            failures.Add($"Setting '{setting}' must use https outside Development.");
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex KeyPattern();
}

internal static class SignInExtensions
{
    /// <summary>
    /// Binds and validates the provider list, registers the accounts feature, and returns the provider keys, which the
    /// caller needs to add one authentication scheme per provider.
    /// </summary>
    public static IReadOnlyList<string> AddHmsSignInSettings(this IServiceCollection services,
        IConfiguration configuration, IHostEnvironment environment, bool requireAdminSecret)
    {
        services.AddOptions<SignInSettings>().BindConfiguration(AccountOptions.Section).ValidateOnStart();
        services.AddSingleton<IValidateOptions<SignInSettings>>(
            new SignInSettingsValidator(environment.IsDevelopment(), requireAdminSecret));

        services.AddAccounts();
        services.AddOptions<AccountOptions>().BindConfiguration(AccountOptions.Section);

        return configuration.GetSection(AccountOptions.Section + ":Providers").GetChildren()
            .Select(section => section.Key)
            .ToList();
    }

    /// <summary>The principal of a <b>validated</b> token, with the account claims of <see cref="AccountClaims"/>.</summary>
    public static async Task<ClaimsPrincipal> WithAccountAsync(this IServiceProvider services, string providerKey,
        ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        var account = await services.GetRequiredService<IAccountService>()
            .ResolveAsync(providerKey, principal, cancellationToken);
        return AccountClaims.Apply(principal, account);
    }
}
