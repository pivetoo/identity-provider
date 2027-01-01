using System.Buffers.Text;
using System.Security.Cryptography;
using IdentityProvider.Domain.Keys;
using IdentityProvider.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace IdentityProvider.Server.Discovery;

internal static class DiscoveryEndpoints
{
    private const string SigningAlgorithm = "RS256";

    public static void MapDiscoveryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/t/{slug}/.well-known/openid-configuration", GetMetadataAsync).AllowAnonymous();
        endpoints.MapGet("/t/{slug}/.well-known/jwks.json", GetKeysAsync).AllowAnonymous();
    }

    private static async Task<Results<Ok<ProviderMetadata>, NotFound>> GetMetadataAsync(
        string slug, TenantDatabase database, PublicUrl publicUrl, CancellationToken cancellationToken)
    {
        if (await database.FindTenantAsync(slug, cancellationToken) is not { } tenant)
        {
            return TypedResults.NotFound();
        }

        var issuer = publicUrl.IssuerOf(tenant.Slug);

        return TypedResults.Ok(new ProviderMetadata(
            issuer, $"{issuer}/.well-known/jwks.json", SubjectTypes: ["public"], SigningAlgorithms: [SigningAlgorithm]));
    }

    private static async Task<Results<Ok<PublishedKeys>, NotFound>> GetKeysAsync(
        string slug, TenantDatabase database, TimeProvider time, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await database.FindTenantAsync(slug, cancellationToken) is not { } tenant)
        {
            return TypedResults.NotFound();
        }

        var retiredAfter = time.GetUtcNow() - SigningKey.PublishedAfterRetirement;
        var keys = await database.InTenantAsync(
            tenant.Id,
            context => context.SigningKeys
                .Where(key => key.RetiredAt == null || key.RetiredAt > retiredAfter)
                .OrderBy(key => key.ActivatesAt)
                .Select(key => new { key.Kid, key.PublicKey })
                .ToListAsync(cancellationToken),
            cancellationToken);

        response.Headers.CacheControl = "public, max-age=3600";
        return TypedResults.Ok(new PublishedKeys([.. keys.Select(key => Publish(key.Kid, key.PublicKey))]));
    }

    private static PublishedKey Publish(Guid kid, byte[] publicKey)
    {
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(publicKey, out _);
        var parameters = rsa.ExportParameters(includePrivateParameters: false);

        return new PublishedKey(
            "RSA", "sig", SigningAlgorithm, kid.ToString(),
            Base64Url.EncodeToString(parameters.Modulus), Base64Url.EncodeToString(parameters.Exponent));
    }
}
