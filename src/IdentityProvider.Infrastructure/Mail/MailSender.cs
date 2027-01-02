using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace IdentityProvider.Infrastructure.Mail;

/// <summary>Hands one message to the mail server. An exception means that the server did not confirm it.</summary>
public sealed class MailSender(MailSettings settings, TimeProvider time)
{
    /// <summary>
    /// Limits the whole delivery. It is shorter than the shortest wait between attempts, so no other worker takes an
    /// e-mail that is still being sent.
    /// </summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public async Task SendAsync(
        string senderName, string recipient, string subject, string text, CancellationToken cancellationToken)
    {
        using var message = new MimeMessage { Subject = subject, Body = new TextPart("plain") { Text = text } };
        message.From.Add(new MailboxAddress(senderName, settings.From));
        message.To.Add(new MailboxAddress(null, recipient));

        using var timeout = new CancellationTokenSource(Timeout, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);

        try
        {
            await SendAsync(message, either.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The mail server did not confirm the message in {Timeout.TotalSeconds} seconds.");
        }
    }

    private async Task SendAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        using var client = new SmtpClient();
        await client.ConnectAsync(settings.Host, settings.Port, settings.Security switch
        {
            MailSecurity.None => SecureSocketOptions.None,
            MailSecurity.Tls => SecureSocketOptions.SslOnConnect,
            _ => SecureSocketOptions.StartTls
        }, cancellationToken);

        if (settings is { Username: { } username, Password: { } password })
        {
            await client.AuthenticateAsync(username, password, cancellationToken);
        }

        await client.SendAsync(message, cancellationToken);

        // From here on the server has the message. Saying goodbye ignores errors, so it cannot cause a second delivery.
        await client.DisconnectAsync(quit: true, cancellationToken);
    }
}
