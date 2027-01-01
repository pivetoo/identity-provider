using System.Security.Cryptography;
using IdentityProvider.Infrastructure.Keys;

namespace IdentityProvider.IntegrationTests;

public class SigningKeyProtectorTests
{
    private static readonly byte[] PrivateKey = RandomNumberGenerator.GetBytes(1200);
    private static readonly Guid Tenant = Guid.CreateVersion7();
    private static readonly Guid Kid = Guid.CreateVersion7();

    private readonly SigningKeyProtector _protector = new(NewMasterKey());

    [Fact]
    public void Decrypts_what_it_encrypted() =>
        Assert.Equal(PrivateKey, _protector.Decrypt(_protector.Encrypt(PrivateKey, Tenant, Kid), Tenant, Kid));

    [Fact]
    public void Same_key_is_encrypted_differently_each_time() =>
        Assert.NotEqual(_protector.Encrypt(PrivateKey, Tenant, Kid), _protector.Encrypt(PrivateKey, Tenant, Kid));

    [Fact]
    public void Key_copied_to_another_tenant_does_not_decrypt()
    {
        var encrypted = _protector.Encrypt(PrivateKey, Tenant, Kid);

        Assert.ThrowsAny<CryptographicException>(() => _protector.Decrypt(encrypted, Guid.CreateVersion7(), Kid));
    }

    [Fact]
    public void Key_copied_to_another_row_does_not_decrypt()
    {
        var encrypted = _protector.Encrypt(PrivateKey, Tenant, Kid);

        Assert.ThrowsAny<CryptographicException>(() => _protector.Decrypt(encrypted, Tenant, Guid.CreateVersion7()));
    }

    [Fact]
    public void Another_master_key_does_not_decrypt()
    {
        var encrypted = _protector.Encrypt(PrivateKey, Tenant, Kid);

        Assert.ThrowsAny<CryptographicException>(
            () => new SigningKeyProtector(NewMasterKey()).Decrypt(encrypted, Tenant, Kid));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(-1)]
    public void Changed_key_does_not_decrypt(int position)
    {
        var encrypted = _protector.Encrypt(PrivateKey, Tenant, Kid);
        encrypted[position < 0 ? ^1 : position] ^= 1;

        Assert.ThrowsAny<CryptographicException>(() => _protector.Decrypt(encrypted, Tenant, Kid));
    }

    private static string NewMasterKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
}
