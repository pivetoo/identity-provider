namespace IdentityProvider.Domain.Users;

public sealed class User
{
    public const int MaxEmailLength = 254;
    public const int MinPasswordLength = 15;
    public const int MaxPasswordLength = 128;

    // They have a meaning of their own in the headers of a message, such as starting another address.
    private const string SpecialCharacters = "<>()[],;:\\\"";

    public User(Guid id, Guid tenantId, string email, string name, string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        Id = id;
        TenantId = tenantId;
        Email = NormalizeEmail(email);
        Name = name;
        PasswordHash = passwordHash;
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>Always in lowercase, so that the same address cannot have two accounts in a tenant.</summary>
    public string Email { get; private set; }

    public bool EmailVerified { get; private set; }

    public string Name { get; private set; }

    public string PasswordHash { get; private set; }

    public bool Active { get; private set; } = true;

    public static string NormalizeEmail(string email)
    {
        var at = email.IndexOf('@');
        var valid = at > 0
            && at == email.LastIndexOf('@')
            && at < email.Length - 1
            && email.Length <= MaxEmailLength
            && !email.Any(character =>
                char.IsWhiteSpace(character) || char.IsControl(character) || SpecialCharacters.Contains(character));

        return valid
            ? email.ToLowerInvariant()
            : throw new ArgumentException($"E-mail '{email}' is not valid.", nameof(email));
    }
}
