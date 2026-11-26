using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Options;

namespace ratisparapi.Infrastructure.Email;

public sealed class SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private readonly EmailOptions _o = options.Value;
    public bool IsConfigured => _o.Enabled && !string.IsNullOrWhiteSpace(_o.Host);

    public async Task SendAsync(string toAddress, string subject, string htmlBody, string textBody, CancellationToken ct = default)
    {
        var message = EmailMessageFactory.Create(_o, toAddress, subject, htmlBody, textBody);
        using var client = new SmtpClient();
        await client.ConnectAsync(_o.Host, _o.Port, _o.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto, ct);
        if (!string.IsNullOrEmpty(_o.Username))
            await client.AuthenticateAsync(_o.Username, _o.Password ?? string.Empty, ct);
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
        logger.LogInformation("Email '{Subject}' sent", subject);
    }
}

/// <summary>Development only: writes real .eml files to a local folder instead of sending.</summary>
public sealed class PickupDirectoryEmailSender(IOptions<EmailOptions> options, ILogger<PickupDirectoryEmailSender> logger) : IEmailSender
{
    private readonly EmailOptions _o = options.Value;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_o.DevelopmentPickupDirectory);

    public async Task SendAsync(string toAddress, string subject, string htmlBody, string textBody, CancellationToken ct = default)
    {
        var dir = Path.GetFullPath(_o.DevelopmentPickupDirectory!);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}.eml");
        await EmailMessageFactory.Create(_o, toAddress, subject, htmlBody, textBody).WriteToAsync(path, ct);
        logger.LogInformation("Development email '{Subject}' written to {Path}", subject, path);
    }
}

public sealed class UnconfiguredEmailSender : IEmailSender
{
    public bool IsConfigured => false;
    public Task SendAsync(string toAddress, string subject, string htmlBody, string textBody, CancellationToken ct = default) =>
        throw new InvalidOperationException("Email delivery is not configured.");
}

internal static class EmailMessageFactory
{
    public static MimeMessage Create(EmailOptions o, string to, string subject, string html, string text)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(o.FromName, o.FromAddress));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new BodyBuilder { HtmlBody = html, TextBody = text }.ToMessageBody();
        return message;
    }
}
