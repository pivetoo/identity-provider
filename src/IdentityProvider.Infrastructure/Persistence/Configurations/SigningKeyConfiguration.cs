using IdentityProvider.Domain.Keys;
using IdentityProvider.Domain.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace IdentityProvider.Infrastructure.Persistence.Configurations;

internal sealed class SigningKeyConfiguration : IEntityTypeConfiguration<SigningKey>
{
    public void Configure(EntityTypeBuilder<SigningKey> builder)
    {
        builder.ToTable("signing_keys", table =>
        {
            table.HasCheckConstraint("ck_signing_keys_status", $"status IN ({EnumText<SigningKeyStatus>.SqlList})");
            table.HasCheckConstraint("ck_signing_keys_retired_at", "(status = 'retired') = (retired_at IS NOT NULL)");
        });

        builder.HasKey(key => key.Kid);
        builder.Property(key => key.Kid).ValueGeneratedNever();
        builder.HasIndex(key => key.TenantId).IsUnique().HasFilter("status = 'active'")
            .HasDatabaseName("ix_signing_keys_one_active_per_tenant");
        builder.HasOne<Tenant>().WithMany().HasForeignKey(key => key.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
