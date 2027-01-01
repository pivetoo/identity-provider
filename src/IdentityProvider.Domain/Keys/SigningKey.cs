namespace IdentityProvider.Domain.Keys;

public enum SigningKeyStatus
{
    Pending,
    Active,
    Retired
}

public sealed class SigningKey
{
    /// <summary>How long a retired key stays published, so that the last tokens it signed can be validated.</summary>
    public static readonly TimeSpan PublishedAfterRetirement = TimeSpan.FromHours(24);

    /// <summary>Creates the first key of a tenant, which signs from the start.</summary>
    public SigningKey(Guid kid, Guid tenantId, byte[] publicKey, byte[] privateKeyEncrypted, DateTimeOffset activatesAt)
    {
        Kid = kid;
        TenantId = tenantId;
        PublicKey = publicKey;
        PrivateKeyEncrypted = privateKeyEncrypted;
        Status = SigningKeyStatus.Active;
        ActivatesAt = activatesAt;
    }

    public Guid Kid { get; private set; }

    public Guid TenantId { get; private set; }

    public byte[] PublicKey { get; private set; }

    public byte[] PrivateKeyEncrypted { get; private set; }

    public SigningKeyStatus Status { get; private set; }

    public DateTimeOffset ActivatesAt { get; private set; }

    public DateTimeOffset? RetiredAt { get; private set; }
}
