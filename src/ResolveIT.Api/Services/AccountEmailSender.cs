using System.Net;
using System.Net.Mail;

namespace ResolveIT.Api.Services;

public interface IAccountEmailSender
{
    bool IsConfigured { get; }
    Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default);
}

public sealed class AccountEmailSender(IConfiguration configuration) : IAccountEmailSender
{
    private string? Host => configuration["Email:Smtp:Host"];
    private string? From => configuration["Email:From"];
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(From);

    public async Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured) throw new InvalidOperationException("SMTP email settings are not configured.");

        using var message = new MailMessage(From!, recipient, subject, body);
        using var client = new SmtpClient(Host!, int.TryParse(configuration["Email:Smtp:Port"], out var port) ? port : 587)
        {
            EnableSsl = !bool.TryParse(configuration["Email:Smtp:EnableSsl"], out var enableSsl) || enableSsl
        };
        var username = configuration["Email:Smtp:Username"];
        var password = configuration["Email:Smtp:Password"];
        if (!string.IsNullOrWhiteSpace(username))
            client.Credentials = new NetworkCredential(username, password ?? string.Empty);

        cancellationToken.ThrowIfCancellationRequested();
        await client.SendMailAsync(message, cancellationToken);
    }
}
