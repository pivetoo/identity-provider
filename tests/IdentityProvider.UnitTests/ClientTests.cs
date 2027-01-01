using IdentityProvider.Domain.Clients;

namespace IdentityProvider.UnitTests;

public class ClientTests
{
    private static readonly byte[] SecretHash = new byte[32];

    [Fact]
    public void Public_client_always_requires_pkce() =>
        Assert.Throws<ArgumentException>(() => Create(ClientType.Public, secretHash: null, requirePkce: false));

    [Fact]
    public void Public_client_cannot_have_a_secret() =>
        Assert.Throws<ArgumentException>(() => Create(ClientType.Public, SecretHash));

    [Fact]
    public void Confidential_client_needs_a_secret() =>
        Assert.Throws<ArgumentException>(() => Create(ClientType.Confidential, secretHash: null));

    [Fact]
    public void Public_client_cannot_use_client_credentials() =>
        Assert.Throws<ArgumentException>(
            () => Create(ClientType.Public, secretHash: null, grantType: GrantType.ClientCredentials));

    [Fact]
    public void Confidential_client_can_turn_pkce_off() =>
        Assert.False(Create(ClientType.Confidential, SecretHash, requirePkce: false).RequirePkce);

    [Theory]
    [InlineData("")]
    [InlineData("two scopes")]
    [InlineData("quoted\"")]
    public void Scope_rejects_characters_that_the_standard_does_not_allow(string scope) =>
        Assert.Throws<ArgumentException>(() => Create(ClientType.Confidential, SecretHash, scope: scope));

    [Theory]
    [InlineData("https://app.example/signin-oidc")]
    [InlineData("https://app.example/callback?source=idp")]
    [InlineData("http://localhost:5000/signin-oidc")]
    [InlineData("http://127.0.0.1/signin-oidc")]
    public void Uri_accepts_https_and_local_addresses(string uri)
    {
        var client = Create(ClientType.Confidential, SecretHash);

        client.AddUri(ClientUriKind.Redirect, uri);

        Assert.Equal(uri, Assert.Single(client.Uris).Uri);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/signin-oidc")]
    [InlineData("http://app.example/signin-oidc")]
    [InlineData("http://localhost.evil.example/")]
    [InlineData("https://app.example/#fragment")]
    [InlineData("https://app.example/#")]
    [InlineData("https://user:password@app.example/")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///etc/passwd")]
    [InlineData("https://app.example/ ")]
    [InlineData("https://app.example/\n")]
    public void Uri_rejects_unsafe_addresses(string uri) =>
        Assert.Throws<ArgumentException>(
            () => Create(ClientType.Confidential, SecretHash).AddUri(ClientUriKind.Redirect, uri));

    private static Client Create(
        ClientType type, byte[]? secretHash, bool requirePkce = true,
        GrantType grantType = GrantType.AuthorizationCode, string scope = "openid") =>
        new(Guid.NewGuid(), Guid.NewGuid(), "app", type, secretHash, requirePkce, [grantType], [scope], apiAudience: null);
}
