using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace IdentityProvider.Infrastructure.Keys;

/// <summary>Encrypts the private keys of the tenants with the master key, using AES-256-GCM.</summary>
public sealed class SigningKeyProtector
{
    /// <summary>Used by Docker Compose and by the tests. It is public, so only development accepts it.</summary>
    public const string SampleMasterKey = "c2FtcGxlIG1hc3RlciBrZXksIG5vdCBhIHNlY3JldCE="; // gitleaks:allow

    internal const string MasterKeySetting = "MasterKey";

    private const int MasterKeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[] _masterKey;

    /// <param name="base64MasterKey">32 random bytes in base64.</param>
    public SigningKeyProtector(string base64MasterKey)
    {
        var key = new byte[MasterKeySize];

        _masterKey = Convert.TryFromBase64String(base64MasterKey, key, out var length) && length == MasterKeySize
            ? key
            : throw new InvalidOperationException($"Setting '{MasterKeySetting}' must be {MasterKeySize} bytes in base64.");
    }

    /// <summary>Compares the bytes, because the same key can be written in base64 in more than one way.</summary>
    internal bool UsesSampleKey => _masterKey.AsSpan().SequenceEqual(Convert.FromBase64String(SampleMasterKey));

    /// <summary>The result only decrypts for the same tenant and key id.</summary>
    /// <returns>Nonce, tag and encrypted key.</returns>
    public byte[] Encrypt(ReadOnlySpan<byte> privateKey, Guid tenantId, Guid kid)
    {
        var result = new byte[NonceSize + TagSize + privateKey.Length];
        var nonce = result.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(_masterKey, TagSize);
        aes.Encrypt(
            nonce, privateKey, result.AsSpan(NonceSize + TagSize), result.AsSpan(NonceSize, TagSize),
            Owner(tenantId, kid));

        return result;
    }

    public byte[] Decrypt(ReadOnlySpan<byte> encrypted, Guid tenantId, Guid kid)
    {
        var privateKey = new byte[encrypted.Length - NonceSize - TagSize];

        using var aes = new AesGcm(_masterKey, TagSize);
        aes.Decrypt(
            encrypted[..NonceSize], encrypted[(NonceSize + TagSize)..], encrypted.Slice(NonceSize, TagSize), privateKey,
            Owner(tenantId, kid));

        return privateKey;
    }

    private static byte[] Owner(Guid tenantId, Guid kid) => [.. tenantId.ToByteArray(), .. kid.ToByteArray()];
}

public static class SigningKeyProtectorSetup
{
    /// <summary>Stops the startup if the master key is missing, malformed, or the sample one outside development.</summary>
    public static IServiceCollection AddSigningKeyProtector(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var protector = new SigningKeyProtector(configuration.GetRequiredSetting(SigningKeyProtector.MasterKeySetting));

        if (protector.UsesSampleKey && !environment.IsDevelopment())
        {
            throw new InvalidOperationException(
                $"Setting '{SigningKeyProtector.MasterKeySetting}' has the public sample value, which only development accepts.");
        }

        return services.AddSingleton(protector);
    }
}
