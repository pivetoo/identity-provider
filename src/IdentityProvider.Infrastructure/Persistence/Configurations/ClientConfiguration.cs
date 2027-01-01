using IdentityProvider.Domain.Clients;
using IdentityProvider.Domain.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace IdentityProvider.Infrastructure.Persistence.Configurations;

internal sealed class ClientConfiguration : IEntityTypeConfiguration<Client>, IEntityTypeConfiguration<ClientUri>
{
    public void Configure(EntityTypeBuilder<Client> builder)
    {
        builder.ToTable("clients", table =>
        {
            table.HasCheckConstraint("ck_clients_type", $"type IN ({EnumText<ClientType>.SqlList})");
            table.HasCheckConstraint(
                "ck_clients_grant_types", $"grant_types <@ ARRAY[{EnumText<GrantType>.SqlList}]::text[]");
            table.HasCheckConstraint("ck_clients_public_requires_pkce", "type <> 'public' OR require_pkce");
            table.HasCheckConstraint("ck_clients_secret", "(type = 'confidential') = (secret_hash IS NOT NULL)");
        });

        builder.Property(client => client.Id).ValueGeneratedNever();
        builder.PrimitiveCollection(client => client.GrantTypes)
            .ElementType(type => type.HasConversion<EnumTextConverter<GrantType>>());
        builder.HasIndex(client => new { client.TenantId, client.ClientId }).IsUnique();
        builder.HasOne<Tenant>().WithMany().HasForeignKey(client => client.TenantId).OnDelete(DeleteBehavior.Restrict);

        // PostgreSQL checks foreign keys without row-level security, so the tenant has to be part of them.
        builder.HasMany(client => client.Uris).WithOne()
            .HasForeignKey(uri => new { uri.TenantId, uri.ClientId })
            .HasPrincipalKey(client => new { client.TenantId, client.Id });
    }

    public void Configure(EntityTypeBuilder<ClientUri> builder)
    {
        builder.ToTable("client_uris", table => table.HasCheckConstraint(
            "ck_client_uris_kind", $"kind IN ({EnumText<ClientUriKind>.SqlList})"));

        builder.HasKey(uri => new { uri.TenantId, uri.ClientId, uri.Kind, uri.Uri });
    }
}
