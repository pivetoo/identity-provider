namespace IdentityProvider.Domain.Clients;

public enum ClientUriKind
{
    Redirect,
    PostLogout
}

/// <summary>An address where the provider may send the browser. It is compared exactly, character by character.</summary>
public sealed class ClientUri
{
    internal ClientUri(Guid tenantId, Guid clientId, ClientUriKind kind, string uri)
    {
        TenantId = tenantId;
        ClientId = clientId;
        Kind = kind;
        Uri = IsValid(uri) ? uri : throw new ArgumentException(
            $"Address '{uri}' must be absolute, without a fragment or credentials, and use HTTPS unless it is local.",
            nameof(uri));
    }

    public Guid TenantId { get; private set; }

    public Guid ClientId { get; private set; }

    public ClientUriKind Kind { get; private set; }

    public string Uri { get; private set; }

    private static bool IsValid(string uri) =>
        uri.All(character => character is > ' ' and <= '~' and not '#')
        && System.Uri.TryCreate(uri, UriKind.Absolute, out var parsed)
        && parsed.UserInfo.Length == 0
        && (parsed.Scheme == System.Uri.UriSchemeHttps
            || (parsed.Scheme == System.Uri.UriSchemeHttp && parsed.IsLoopback));
}
