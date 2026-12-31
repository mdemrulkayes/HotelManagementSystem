#nullable enable
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MimeKit;

namespace HotelManagementSystem.Api.Infrastructure.Email;

public enum EmailSecurity
{
    None,
    StartTls,
}

public sealed class EmailOptions
{
    public const string Section = "Email";

    /// <summary>Empty switches email off.</summary>
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public EmailSecurity Security { get; set; } = EmailSecurity.StartTls;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? FromAddress { get; set; }
    public string FromName { get; set; } = "Hotel Management System";

    public bool IsEnabled => !string.IsNullOrWhiteSpace(Host);
}

public static class EmailExtensions
{
    public static IServiceCollection AddHmsEmail(this IServiceCollection services)
    {
        services.AddOptions<EmailOptions>()
            .BindConfiguration(EmailOptions.Section)
            .Validate(o => !o.IsEnabled || o.Port is > 0 and <= 65535,
                "Setting 'Email:Port' must be between 1 and 65535.")
            .Validate(o => !o.IsEnabled || MailboxAddress.TryParse(o.FromAddress, out _),
                "Setting 'Email:FromAddress' must be an email address when 'Email:Host' is set.")
            .Validate(o => !o.IsEnabled || string.IsNullOrEmpty(o.Username) == string.IsNullOrEmpty(o.Password),
                "Settings 'Email:Username' and 'Email:Password' must be set together.")
            .Validate<IHostEnvironment>((o, environment) =>
                    !o.IsEnabled || o.Security != EmailSecurity.None || environment.IsDevelopment(),
                "Setting 'Email:Security' may be 'None' only in Development.")
            .ValidateOnStart();

        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddScoped<EmailOutboxProcessor>();
        services.AddHostedService<HotelManagementSystem.Api.Workers.EmailWorker>();
        return services;
    }
}
