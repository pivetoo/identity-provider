using System.Security.Cryptography;
using System.Text;
using IdentityProvider.Domain.Clients;
using IdentityProvider.Domain.Keys;
using IdentityProvider.Domain.Tenants;
using IdentityProvider.Domain.Users;
using IdentityProvider.Infrastructure.Keys;
using IdentityProvider.Infrastructure.Persistence;
using IdentityProvider.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace IdentityProvider.Infrastructure.Seeding;

/// <summary>Creates the tenants, users and clients that are missing. What already exists is never changed.</summary>
internal sealed class Seeder(TenantDatabase database, SigningKeyProtector protector, TimeProvider time)
{
    // A shorter secret could be guessed from its SHA-256 hash.
    private const int MinSecretLength = 32;
    private const int SigningKeySize = 2048;

    public async Task SeedAsync(SeedTenant seed, CancellationToken cancellationToken)
    {
        var existing = await database.FindTenantAsync(seed.Slug, cancellationToken);
        var tenant = existing ?? new Tenant(Guid.CreateVersion7(), seed.Slug, seed.Name);

        await database.InTenantAsync(tenant.Id, async context =>
        {
            if (existing is null)
            {
                context.Tenants.Add(tenant);
                context.SigningKeys.Add(CreateSigningKey(tenant.Id));
            }

            // The owner can be a superuser, who sees every tenant, so these queries name the tenant themselves.
            foreach (var user in seed.Users ?? [])
            {
                var email = User.NormalizeEmail(user.Email);
                if (!await context.Users.AnyAsync(
                    row => row.TenantId == tenant.Id && row.Email == email, cancellationToken))
                {
                    context.Users.Add(CreateUser(tenant.Id, user));
                }
            }

            foreach (var client in seed.Clients ?? [])
            {
                if (!await context.Clients.AnyAsync(
                    row => row.TenantId == tenant.Id && row.ClientId == client.ClientId, cancellationToken))
                {
                    context.Clients.Add(CreateClient(tenant.Id, client));
                }
            }

            return await context.SaveChangesAsync(cancellationToken);
        }, cancellationToken);
    }

    private SigningKey CreateSigningKey(Guid tenantId)
    {
        var kid = Guid.CreateVersion7();
        using var rsa = RSA.Create(SigningKeySize);
        var privateKey = protector.Encrypt(rsa.ExportPkcs8PrivateKey(), tenantId, kid);

        return new SigningKey(kid, tenantId, rsa.ExportSubjectPublicKeyInfo(), privateKey, time.GetUtcNow());
    }

    private static User CreateUser(Guid tenantId, SeedUser seed)
    {
        if (seed.Password.Length is < User.MinPasswordLength or > User.MaxPasswordLength)
        {
            throw new ArgumentException(
                $"The password of '{seed.Email}' must have {User.MinPasswordLength} to {User.MaxPasswordLength} characters.");
        }

        return new User(Guid.CreateVersion7(), tenantId, seed.Email, seed.Name, PasswordHasher.Hash(seed.Password));
    }

    private static Client CreateClient(Guid tenantId, SeedClient seed)
    {
        if (seed.Secret is { Length: < MinSecretLength })
        {
            throw new ArgumentException(
                $"The secret of client '{seed.ClientId}' must have at least {MinSecretLength} characters.");
        }

        var secretHash = seed.Secret is null ? null : SHA256.HashData(Encoding.UTF8.GetBytes(seed.Secret));
        var client = new Client(
            Guid.CreateVersion7(), tenantId, seed.ClientId, seed.Type, secretHash, seed.RequirePkce,
            seed.GrantTypes ?? [], seed.Scopes ?? [], seed.ApiAudience);

        foreach (var uri in seed.RedirectUris ?? [])
        {
            client.AddUri(ClientUriKind.Redirect, uri);
        }

        foreach (var uri in seed.PostLogoutRedirectUris ?? [])
        {
            client.AddUri(ClientUriKind.PostLogout, uri);
        }

        return client;
    }
}
