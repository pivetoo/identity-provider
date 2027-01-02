using IdentityProvider.Domain.Clients;
using IdentityProvider.Domain.Emails;
using IdentityProvider.Domain.Keys;
using IdentityProvider.Domain.Tenants;
using IdentityProvider.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace IdentityProvider.Infrastructure.Persistence;

/// <summary>
/// Except for <see cref="Tenants"/>, every table looks empty outside <see cref="TenantDatabase.InTenantAsync"/>.
/// </summary>
public sealed class ProviderDbContext(DbContextOptions<ProviderDbContext> options) : DbContext(options)
{
    public DbSet<Tenant> Tenants => Set<Tenant>();

    public DbSet<User> Users => Set<User>();

    public DbSet<Client> Clients => Set<Client>();

    public DbSet<SigningKey> SigningKeys => Set<SigningKey>();

    public DbSet<Email> Emails => Set<Email>();

    /// <summary>Settings that shape the model. Every place that builds a context must use them.</summary>
    internal static void ConfigureModel(DbContextOptionsBuilder options) => options.UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ProviderDbContext).Assembly);

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<ClientType>().HaveConversion<EnumTextConverter<ClientType>>();
        configurationBuilder.Properties<ClientUriKind>().HaveConversion<EnumTextConverter<ClientUriKind>>();
        configurationBuilder.Properties<EmailKind>().HaveConversion<EnumTextConverter<EmailKind>>();
        configurationBuilder.Properties<SigningKeyStatus>().HaveConversion<EnumTextConverter<SigningKeyStatus>>();
    }
}
