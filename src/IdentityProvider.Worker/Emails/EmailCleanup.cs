using IdentityProvider.Domain.Emails;
using IdentityProvider.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace IdentityProvider.Worker.Emails;

/// <summary>Deletes old e-mails, sent or not, so that addresses are not kept longer than needed.</summary>
public sealed class EmailCleanup(
    IServiceScopeFactory scopeFactory, TimeProvider time, ILogger<EmailCleanup> logger) : BackgroundService
{
    /// <summary>The PostgreSQL advisory lock that keeps two workers from deleting at the same time.</summary>
    public const long LockId = 1;

    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);

        do
        {
            await RunOnceAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<TenantDatabase>();
            var limit = time.GetUtcNow() - Email.KeptFor;

            foreach (var tenant in await database.ListTenantsAsync(cancellationToken))
            {
                var deleted = await database.InTenantAsync(
                    tenant.Id, context => DeleteAsync(context, limit, cancellationToken), cancellationToken);

                if (deleted > 0)
                {
                    logger.LogInformation("Deleted {Count} old e-mails of tenant {Tenant}", deleted, tenant.Slug);
                }
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Old e-mails could not be deleted");
        }
    }

    private static async Task<int> DeleteAsync(
        ProviderDbContext context, DateTimeOffset limit, CancellationToken cancellationToken)
    {
        // The lock ends with the transaction.
        var alone = await context.Database
            .SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({LockId}) AS \"Value\"")
            .SingleAsync(cancellationToken);

        return alone
            ? await context.Emails.Where(email => email.CreatedAt <= limit).ExecuteDeleteAsync(cancellationToken)
            : 0;
    }
}
