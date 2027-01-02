using IdentityProvider.Domain.Emails;
using IdentityProvider.Infrastructure.Persistence;

namespace IdentityProvider.Worker.Emails;

internal static class TestEmail
{
    /// <summary>Queues a test e-mail. The running worker sends it, so this also proves that the queue works.</summary>
    public static async Task QueueAsync(IServiceProvider services, string slug, string recipient)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<TenantDatabase>();
        var time = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        var tenant = await database.FindTenantAsync(slug, CancellationToken.None)
            ?? throw new ArgumentException($"Tenant '{slug}' does not exist.");
        var email = new Email(Guid.CreateVersion7(), tenant.Id, EmailKind.Test, recipient, time.GetUtcNow());

        await database.InTenantAsync(tenant.Id, context =>
        {
            context.Emails.Add(email);
            return context.SaveChangesAsync();
        }, CancellationToken.None);

        Console.WriteLine($"Queued a test e-mail from '{tenant.Slug}' to '{email.Recipient}'. The running worker will send it.");
    }
}
