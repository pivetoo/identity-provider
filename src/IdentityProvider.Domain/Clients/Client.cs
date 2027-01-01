namespace IdentityProvider.Domain.Clients;

/// <summary>An application that sends people here to sign in, or that calls the management API.</summary>
public sealed class Client
{
    private readonly List<ClientUri> _uris = [];

    public Client(
        Guid id, Guid tenantId, string clientId, ClientType type, byte[]? secretHash, bool requirePkce,
        IEnumerable<GrantType> grantTypes, IEnumerable<string> scopes, string? apiAudience)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        GrantTypes = [.. grantTypes.Distinct()];
        Scopes = [.. scopes.Distinct()];

        if (type == ClientType.Public && (secretHash is not null || !requirePkce))
        {
            throw new ArgumentException($"Public client '{clientId}' must require PKCE and have no secret.");
        }

        if (type == ClientType.Public && GrantTypes.Contains(GrantType.ClientCredentials))
        {
            throw new ArgumentException($"Public client '{clientId}' has no credentials to use as a grant.");
        }

        if (type == ClientType.Confidential && secretHash is null)
        {
            throw new ArgumentException($"Confidential client '{clientId}' needs a secret.");
        }

        if (Scopes.FirstOrDefault(scope => !IsValidScope(scope)) is { } invalidScope)
        {
            throw new ArgumentException($"Scope '{invalidScope}' of client '{clientId}' is not valid.");
        }

        Id = id;
        TenantId = tenantId;
        ClientId = clientId;
        Type = type;
        SecretHash = secretHash;
        RequirePkce = requirePkce;
        ApiAudience = apiAudience;
    }

    // Used by EF Core.
    private Client()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>The public identifier that the application sends. Unique inside the tenant.</summary>
    public string ClientId { get; private set; } = null!;

    public ClientType Type { get; private set; }

    public byte[]? SecretHash { get; private set; }

    public bool RequirePkce { get; private set; }

    public List<GrantType> GrantTypes { get; private set; } = [];

    public List<string> Scopes { get; private set; } = [];

    public string? ApiAudience { get; private set; }

    public bool Active { get; private set; } = true;

    public IReadOnlyCollection<ClientUri> Uris => _uris;

    public void AddUri(ClientUriKind kind, string uri) => _uris.Add(new ClientUri(TenantId, Id, kind, uri));

    // RFC 6749, section 3.3.
    private static bool IsValidScope(string scope) =>
        scope.Length > 0 && scope.All(character => character is > ' ' and <= '~' and not '"' and not '\\');
}
