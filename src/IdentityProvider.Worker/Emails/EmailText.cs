using IdentityProvider.Domain.Emails;
using IdentityProvider.Domain.Tenants;

namespace IdentityProvider.Worker.Emails;

internal static class EmailText
{
    public static (string Subject, string Text) For(EmailKind kind, Tenant tenant) => kind switch
    {
        EmailKind.Test => (
            $"Test e-mail from {tenant.Name}", $"This message confirms that {tenant.Name} can send e-mails."),
        _ => throw new NotSupportedException($"There is no text for e-mails of kind {kind}.")
    };
}
