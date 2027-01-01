using IdentityProvider.Domain.Clients;

namespace IdentityProvider.Infrastructure.Seeding;

internal sealed record SeedTenant(string Slug, string Name, SeedUser[]? Users = null, SeedClient[]? Clients = null);

internal sealed record SeedUser(string Email, string Name, string Password);

internal sealed record SeedClient(
    string ClientId,
    ClientType Type,
    string? Secret = null,
    bool RequirePkce = true,
    GrantType[]? GrantTypes = null,
    string[]? Scopes = null,
    string? ApiAudience = null,
    string[]? RedirectUris = null,
    string[]? PostLogoutRedirectUris = null);
