using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;

namespace IdentityProvider.Infrastructure.Security;

/// <summary>Hashes passwords with Argon2id, in the text format that other libraries also read.</summary>
internal static class PasswordHasher
{
    private const int SaltSize = 16;
    private const int HashSize = 32;

    // The minimum that OWASP recommends. Memory is in KiB.
    private const int Memory = 19 * 1024;
    private const int Iterations = 2;
    private const int Threads = 1;

    private static readonly Argon2id Algorithm = PasswordBasedKeyDerivationAlgorithm.Argon2id(
        new Argon2Parameters { MemorySize = Memory, NumberOfPasses = Iterations, DegreeOfParallelism = Threads });

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);

        // Given a string, NSec hashes its UTF-16 bytes, and no other library would recognize the result.
        var hash = Algorithm.DeriveBytes(Encoding.UTF8.GetBytes(password), salt, HashSize);

        return $"$argon2id$v=19$m={Memory},t={Iterations},p={Threads}${Encode(salt)}${Encode(hash)}";
    }

    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=');
}
