using IdentityProvider.Domain.Emails;
using IdentityProvider.Domain.Tenants;
using IdentityProvider.Infrastructure.Mail;
using IdentityProvider.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace IdentityProvider.Worker.Emails;

/// <summary>
/// Sends the queued e-mails. One may arrive more than once: whenever the confirmation of the mail server is not
/// received or not saved, the e-mail is sent again.
/// </summary>
public sealed class EmailDispatcher(
    IServiceScopeFactory scopeFactory, MailSender sender, TimeProvider time, ILogger<EmailDispatcher> logger)
    : BackgroundService
{
    private const int SaveAttempts = 5;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SaveRetryInterval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            if (!await RunOnceAsync(stoppingToken))
            {
                await Task.Delay(PollInterval, stoppingToken);
            }
        }
    }

    /// <summary>
    /// Takes at most one e-mail of each tenant, so that a long queue in one does not delay the others.
    /// Returns whether it found any.
    /// </summary>
    public async Task<bool> RunOnceAsync(CancellationToken cancellationToken)
    {
        var found = false;

        foreach (var tenant in await ListTenantsAsync(cancellationToken))
        {
            if (await ClaimAsync(tenant, cancellationToken) is { } email)
            {
                found = true;
                await DeliverAsync(tenant, email, cancellationToken);
            }
        }

        return found;
    }

    private async Task<List<Tenant>> ListTenantsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<TenantDatabase>().ListTenantsAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "The tenants could not be read");
            return [];
        }
    }

    // The attempt is committed before anything is sent. If this worker stops, the next attempt is already scheduled.
    private async Task<Email?> ClaimAsync(Tenant tenant, CancellationToken cancellationToken)
    {
        try
        {
            var now = time.GetUtcNow();

            return await InTenantAsync(tenant, async context =>
            {
                // SKIP LOCKED lets several workers take different e-mails at the same time.
                var due = await context.Emails.FromSql(
                    $"""
                    SELECT * FROM emails
                    WHERE next_attempt_at <= {now}
                    ORDER BY next_attempt_at
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED
                    """).ToListAsync(cancellationToken);
                var email = due.SingleOrDefault();

                // Read again, because waiting for the database must not shorten the time left to send.
                email?.StartAttempt(time.GetUtcNow());
                await context.SaveChangesAsync(cancellationToken);
                return email;
            }, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "The e-mail queue of tenant {Tenant} could not be read", tenant.Slug);
            return null;
        }
    }

    private async Task DeliverAsync(Tenant tenant, Email email, CancellationToken cancellationToken)
    {
        try
        {
            var (subject, text) = EmailText.For(email.Kind, tenant);
            await sender.SendAsync(tenant.Name, email.Recipient, subject, text, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            if (email.NextAttemptAt is null)
            {
                logger.LogError(
                    "E-mail {EmailId} was abandoned after {Attempts} attempts: {Reason}",
                    email.Id, email.Attempts, exception.Message);
            }
            else
            {
                logger.LogWarning(
                    "E-mail {EmailId} was not sent and will be tried again at {NextAttemptAt:u}: {Reason}",
                    email.Id, email.NextAttemptAt, exception.Message);
            }

            return;
        }

        email.MarkSent(time.GetUtcNow());
        await SaveSentAsync(tenant, email);
    }

    // Tried a few times, because giving up sends the e-mail again. Not cancelled during shutdown for the same reason.
    private async Task SaveSentAsync(Tenant tenant, Email email)
    {
        for (var attempt = 1; attempt <= SaveAttempts; attempt++)
        {
            try
            {
                await InTenantAsync(tenant, context => context.Emails
                    .Where(row => row.Id == email.Id)
                    .ExecuteUpdateAsync(row => row
                        .SetProperty(saved => saved.SentAt, email.SentAt)
                        .SetProperty(saved => saved.NextAttemptAt, email.NextAttemptAt)), CancellationToken.None);
                return;
            }
            catch (Exception) when (attempt < SaveAttempts)
            {
                await Task.Delay(SaveRetryInterval);
            }
            catch (Exception exception)
            {
                logger.LogError(
                    exception, "E-mail {EmailId} was sent, but may be sent again: this could not be saved", email.Id);
            }
        }
    }

    private async Task<T> InTenantAsync<T>(
        Tenant tenant, Func<ProviderDbContext, Task<T>> work, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TenantDatabase>()
            .InTenantAsync(tenant.Id, work, cancellationToken);
    }
}
