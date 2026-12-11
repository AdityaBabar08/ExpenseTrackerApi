using ExpenseTracker.Configuration;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace ExpenseTracker.Services;

public class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    private const int ImplicitTlsPort = 465;

    public async Task SendAsync(string to, string subject, string body, CancellationToken cancellationToken)
    {
        var email = options.Value;

        using var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(email.From));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };

        var security = !email.UseTls ? SecureSocketOptions.None
            : email.SmtpPort == ImplicitTlsPort ? SecureSocketOptions.SslOnConnect
            : SecureSocketOptions.StartTls;

        using var client = new SmtpClient();
        await client.ConnectAsync(email.SmtpHost, email.SmtpPort, security, cancellationToken);
        if (!string.IsNullOrEmpty(email.Username))
            await client.AuthenticateAsync(email.Username, email.Password ?? string.Empty, cancellationToken);

        // The server has accepted the email once this returns. A failed goodbye must not count as a failed email,
        // so the connection is simply closed.
        await client.SendAsync(new SendRequest(message), cancellationToken);
    }
}
