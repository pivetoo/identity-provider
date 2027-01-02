using IdentityProvider.Domain.Users;
using Microsoft.Extensions.Configuration;

namespace IdentityProvider.Infrastructure.Mail;

/// <summary>
/// How the connection to the mail server is encrypted. There is no option to encrypt only if the server offers it,
/// because an attacker in between can remove the offer.
/// </summary>
public enum MailSecurity
{
    /// <summary>Starts in plain text and refuses to continue without TLS. Usually port 587.</summary>
    StartTls,

    /// <summary>TLS from the first byte. Usually port 465.</summary>
    Tls,

    /// <summary>Plain text, for a mail server on the same machine.</summary>
    None
}

public sealed record MailSettings(
    string Host, int Port, MailSecurity Security, string From, string? Username, string? Password)
{
    private const int DefaultPort = 587;

    /// <summary>Stops the startup if a setting is missing or wrong, instead of failing on the first e-mail.</summary>
    public static MailSettings FromConfiguration(IConfiguration configuration)
    {
        var username = configuration["Mail:Username"];

        return new MailSettings(
            configuration.GetRequiredSetting("Mail:Host"),
            ReadPort(configuration["Mail:Port"]),
            ReadSecurity(configuration["Mail:Security"]),
            ReadFrom(configuration.GetRequiredSetting("Mail:From")),
            username,
            username is null ? null : configuration.GetRequiredSetting("Mail:Password"));
    }

    private static int ReadPort(string? text) => text switch
    {
        null => DefaultPort,
        _ when ushort.TryParse(text, out var port) && port > 0 => port,
        _ => throw new InvalidOperationException("Setting 'Mail:Port' must be a number from 1 to 65535.")
    };

    private static MailSecurity ReadSecurity(string? text) => text switch
    {
        null or nameof(MailSecurity.StartTls) => MailSecurity.StartTls,
        nameof(MailSecurity.Tls) => MailSecurity.Tls,
        nameof(MailSecurity.None) => MailSecurity.None,
        _ => throw new InvalidOperationException("Setting 'Mail:Security' must be StartTls, Tls or None.")
    };

    private static string ReadFrom(string text)
    {
        try
        {
            return User.NormalizeEmail(text);
        }
        catch (ArgumentException error)
        {
            throw new InvalidOperationException("Setting 'Mail:From' must be an e-mail address.", error);
        }
    }
}
