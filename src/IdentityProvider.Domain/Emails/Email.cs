using IdentityProvider.Domain.Users;

namespace IdentityProvider.Domain.Emails;

/// <summary>A message waiting to be delivered. It never holds a link or a token, only what is needed to write it.</summary>
public sealed class Email
{
    /// <summary>How long a row is kept, sent or not.</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromHours(24);

    /// <summary>The wait after each failed attempt. When they run out, the e-mail is abandoned.</summary>
    private static readonly TimeSpan[] Waits =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60)];

    public static readonly int MaxAttempts = Waits.Length + 1;

    public Email(Guid id, Guid tenantId, EmailKind kind, string recipient, DateTimeOffset createdAt)
    {
        Id = id;
        TenantId = tenantId;
        Kind = kind;
        Recipient = User.NormalizeEmail(recipient);
        NextAttemptAt = createdAt;
        CreatedAt = createdAt;
    }

    /// <summary>Used to read the queue, without validation: a bad address must fail when sending, not when reading.</summary>
    private Email() => Recipient = "";

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public EmailKind Kind { get; private set; }

    public string Recipient { get; private set; }

    public int Attempts { get; private set; }

    /// <summary>Null when there is nothing left to do: it was sent, or the last attempt has started.</summary>
    public DateTimeOffset? NextAttemptAt { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// Counts the attempt and schedules the next one before anything is sent, so that stopping halfway is the same
    /// as failing.
    /// </summary>
    public void StartAttempt(DateTimeOffset now)
    {
        if (NextAttemptAt is null || NextAttemptAt > now)
        {
            throw new InvalidOperationException($"E-mail {Id} is not due.");
        }

        NextAttemptAt = Attempts < Waits.Length ? now + Waits[Attempts] : null;
        Attempts++;
    }

    public void MarkSent(DateTimeOffset now)
    {
        SentAt = now;
        NextAttemptAt = null;
    }
}
