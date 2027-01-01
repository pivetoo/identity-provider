using IdentityProvider.Domain.Tenants;
using Microsoft.EntityFrameworkCore;

namespace IdentityProvider.Infrastructure.Persistence;

/// <summary>The only way to reach the rows of a tenant. PostgreSQL hides them from any other query.</summary>
public sealed class TenantDatabase(ProviderDbContext context)
{
    public async Task<Tenant?> FindTenantAsync(string slug, CancellationToken cancellationToken) =>
        Tenant.IsValidSlug(slug)
            ? await context.Tenants.SingleOrDefaultAsync(tenant => tenant.Slug == slug, cancellationToken)
            : null;

    /// <summary>Runs the work in a transaction that names the tenant. The name ends with the transaction.</summary>
    public async Task<T> InTenantAsync<T>(
        Guid tenantId, Func<ProviderDbContext, Task<T>> work, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlAsync(
            $"SELECT set_config('identity.tenant_id', {tenantId.ToString()}, true)", cancellationToken);

        var result = await work(context);

        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
