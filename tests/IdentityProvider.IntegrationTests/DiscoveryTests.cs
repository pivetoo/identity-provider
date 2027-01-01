using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using IdentityProvider.Infrastructure.Keys;

namespace IdentityProvider.IntegrationTests;

[Collection(nameof(TestDatabase))]
[Trait("Requires", "Docker")]
public sealed class DiscoveryTests(TestDatabase database) : IAsyncDisposable
{
    private readonly WebProcessFactory<Server.Program> _server = new(database.As("identity_server"));

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Theory]
    [InlineData("acme")]
    [InlineData("globex")]
    public async Task Each_tenant_has_its_own_issuer(string tenant)
    {
        var metadata = await GetAsync($"/t/{tenant}/.well-known/openid-configuration");

        Assert.Equal(
            $$"""
            {"issuer":"http://localhost:8090/t/{{tenant}}","jwks_uri":"http://localhost:8090/t/{{tenant}}/.well-known/jwks.json","subject_types_supported":["public"],"id_token_signing_alg_values_supported":["RS256"]}
            """,
            metadata.GetRawText());
    }

    [Theory]
    [InlineData("Host")]
    [InlineData("X-Forwarded-Host")]
    public async Task Issuer_does_not_come_from_the_request(string header)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/t/acme/.well-known/openid-configuration");
        request.Headers.TryAddWithoutValidation(header, "evil.example");

        var response = await _server.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains("\"http://localhost:8090/t/acme\"", body);
        Assert.DoesNotContain("evil.example", body);
    }

    [Fact]
    public async Task Published_keys_have_no_private_part_and_can_be_cached()
    {
        var response = await _server.CreateClient()
            .GetAsync("/t/acme/.well-known/jwks.json", TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var key = Assert.Single(JsonDocument.Parse(body).RootElement.GetProperty("keys").EnumerateArray());

        Assert.Equal(["kty", "use", "alg", "kid", "n", "e"], key.EnumerateObject().Select(property => property.Name));
        Assert.Equal(["RSA", "sig", "RS256"], new[] { "kty", "use", "alg" }.Select(name => key.GetProperty(name).GetString()));
        Assert.Equal(TimeSpan.FromHours(1), response.Headers.CacheControl?.MaxAge);
    }

    [Fact]
    public async Task A_signature_of_one_tenant_is_only_valid_with_its_own_keys()
    {
        var signature = Convert.FromBase64String(await SignAsync("acme", "message"u8.ToArray()));

        Assert.True(await VerifyAsync("acme", "message"u8.ToArray(), signature));
        Assert.False(await VerifyAsync("globex", "message"u8.ToArray(), signature));
    }

    [Fact]
    public async Task Pending_and_recently_retired_keys_are_published_too()
    {
        static string Add(string status, string activatesAt, string retiredAt) =>
            $"""
            INSERT INTO signing_keys (kid, tenant_id, public_key, private_key_encrypted, status, activates_at, retired_at)
            SELECT uuidv7(), t.id, k.public_key, '', '{status}', {activatesAt}, {retiredAt}
            FROM tenants t, signing_keys k JOIN tenants acme ON acme.id = k.tenant_id AND acme.slug = 'acme'
            WHERE t.slug = 'rotation';
            """;

        await TestDatabase.ExecuteAsync(
            database.ProviderSuperuser,
            "INSERT INTO tenants (id, slug, name) VALUES (uuidv7(), 'rotation', 'Rotation');"
                + Add("retired", "now() - interval '200 days'", "now() - interval '25 hours'")
                + Add("retired", "now() - interval '100 days'", "now() - interval '23 hours'")
                + Add("active", "now() - interval '10 days'", "null")
                + Add("pending", "now() + interval '1 hour'", "null"));

        try
        {
            var published = (await GetAsync("/t/rotation/.well-known/jwks.json")).GetProperty("keys").EnumerateArray()
                .Select(key => key.GetProperty("kid").GetString()).Order();
            var expected = await TestDatabase.QueryAsync(
                database.ProviderSuperuser,
                """
                SELECT kid FROM signing_keys JOIN tenants t ON t.id = tenant_id
                WHERE slug = 'rotation' AND (retired_at IS NULL OR retired_at > now() - interval '24 hours')
                """);

            Assert.Equal(3, expected.Count);
            Assert.Equal(expected.Order(), published);
        }
        finally
        {
            await TestDatabase.ExecuteAsync(
                database.ProviderSuperuser,
                """
                DELETE FROM signing_keys USING tenants t WHERE t.id = tenant_id AND slug = 'rotation';
                DELETE FROM tenants WHERE slug = 'rotation';
                """);
        }
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("ACME")]
    [InlineData("acme%20")]
    [InlineData("acme%0A")]
    [InlineData("acme'--")]
    [InlineData("%C3%28")]
    public async Task Unknown_tenants_do_not_exist(string slug)
    {
        foreach (var document in new[] { "openid-configuration", "jwks.json" })
        {
            var response = await _server.CreateClient()
                .GetAsync($"/t/{slug}/.well-known/{document}", TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task A_very_long_tenant_name_does_not_exist() => await Unknown_tenants_do_not_exist(new string('a', 7_000));

    private async Task<JsonElement> GetAsync(string path)
    {
        var body = await _server.CreateClient().GetStringAsync(path, TestContext.Current.CancellationToken);

        return JsonDocument.Parse(body).RootElement;
    }

    private async Task<string> SignAsync(string tenant, byte[] message)
    {
        var key = Assert.Single(await TestDatabase.QueryAsync(
            database.ProviderSuperuser,
            $"""
            SELECT tenant_id, kid, encode(private_key_encrypted, 'base64')
            FROM signing_keys JOIN tenants t ON t.id = tenant_id WHERE slug = '{tenant}'
            """)).Split('|');

        using var rsa = RSA.Create();
        rsa.ImportPkcs8PrivateKey(
            new SigningKeyProtector(SigningKeyProtector.SampleMasterKey).Decrypt(
                Convert.FromBase64String(key[2]), Guid.Parse(key[0]), Guid.Parse(key[1])),
            out _);

        return Convert.ToBase64String(rsa.SignData(message, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    private async Task<bool> VerifyAsync(string tenant, byte[] message, byte[] signature)
    {
        var key = Assert.Single((await GetAsync($"/t/{tenant}/.well-known/jwks.json")).GetProperty("keys").EnumerateArray());
        byte[] Number(string name) => System.Buffers.Text.Base64Url.DecodeFromChars(key.GetProperty(name).GetString());

        using var rsa = RSA.Create(new RSAParameters { Modulus = Number("n"), Exponent = Number("e") });

        return rsa.VerifyData(message, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    }
}
