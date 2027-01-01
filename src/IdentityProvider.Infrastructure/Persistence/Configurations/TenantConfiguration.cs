using IdentityProvider.Domain.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace IdentityProvider.Infrastructure.Persistence.Configurations;

internal sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> builder)
    {
        builder.ToTable("tenants", table => table.HasCheckConstraint(
            "ck_tenants_slug", "slug ~ '^[a-z0-9]+(-[a-z0-9]+)*$'"));

        builder.Property(tenant => tenant.Id).ValueGeneratedNever();
        builder.Property(tenant => tenant.Slug).HasMaxLength(Tenant.MaxSlugLength);
        builder.HasIndex(tenant => tenant.Slug).IsUnique();
    }
}
