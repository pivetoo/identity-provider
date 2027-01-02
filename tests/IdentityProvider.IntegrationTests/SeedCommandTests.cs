using System.Security.Cryptography;
using System.Text;
using IdentityProvider.Infrastructure.Keys;
using Npgsql;
using NSec.Cryptography;

namespace IdentityProvider.IntegrationTests;

[Collection(nameof(TestDatabase))]
[Trait("Requires", "Docker")]
public class SeedCommandTests(TestDatabase database)
{
    private const string Contents =
        """
        SELECT slug, t.name, u.email, u.name, c.client_id, c.type, c.require_pkce, c.grant_types::text, c.scopes::text,
            (SELECT string_agg(kind || ' ' || uri, ', ' ORDER BY kind DESC) FROM client_uris r WHERE r.client_id = c.id),
            (SELECT string_agg(status, ', ') FROM signing_keys k WHERE k.tenant_id = t.id)
        FROM tenants t JOIN users u ON u.tenant_id = t.id JOIN clients c ON c.tenant_id = t.id
        WHERE slug IN ('acme', 'globex') ORDER BY slug
        """;

    private static readonly string[] SampleContents =
    [
        "acme|Acme|maria@example.com|Maria Silva|sample-app|confidential|True|{authorization_code,refresh_token}|"
            + "{openid,profile,email,offline_access}|redirect http://localhost:8092/signin-oidc, "
            + "post_logout http://localhost:8092/signout-callback-oidc|active",
        "globex|Globex|maria@example.com|Maria Silva|sample-app|confidential|True|{authorization_code,refresh_token}|"
            + "{openid,profile,email,offline_access}|redirect http://localhost:8093/signin-oidc, "
            + "post_logout http://localhost:8093/signout-callback-oidc|active"
    ];

    [Fact]
    public async Task Creates_the_sample_tenants_and_changes_nothing_when_it_runs_again()
    {
        const string everything = "SELECT (SELECT json_agg(x)::text FROM (SELECT * FROM {0} ORDER BY 1, 2) x)";
        string[] tables = ["tenants", "users", "clients", "client_uris", "signing_keys"];
        Task<List<string>[]> ReadAsync() => Task.WhenAll(
            tables.Select(table => TestDatabase.QueryAsync(database.ProviderSuperuser, string.Format(everything, table))));

        Assert.Equal(SampleContents, await TestDatabase.QueryAsync(database.ProviderSuperuser, Contents));

        var before = await ReadAsync();
        var (exitCode, output) = await WorkerProcess.RunAsync(database.SeedSettings, "seed");

        Assert.True(exitCode == 0, output);
        Assert.Equal(before, await ReadAsync());
    }

    [Fact]
    public async Task Works_with_an_owner_that_skips_row_level_security()
    {
        // The PostgreSQL image makes its user a superuser, so this is what happens in Docker Compose.
        await TestDatabase.ExecuteAsync(database.Superuser, "CREATE DATABASE superuser_owned");
        var owner = new NpgsqlConnectionStringBuilder(database.Superuser) { Database = "superuser_owned" }.ConnectionString;

        foreach (var (command, settings) in new[] { ("migrate", database.MigrateSettings), ("seed", database.SeedSettings) })
        {
            settings["ConnectionStrings:Postgres"] = owner;
            var (exitCode, output) = await WorkerProcess.RunAsync(settings, command);
            Assert.True(exitCode == 0, output);
        }

        Assert.Equal(SampleContents, await TestDatabase.QueryAsync(owner, Contents));
    }

    [Fact]
    public async Task Stores_no_secret_in_plain_text()
    {
        var password = Assert.Single(await TestDatabase.QueryAsync(
            database.ProviderSuperuser,
            "SELECT password_hash FROM users u JOIN tenants t ON t.id = u.tenant_id WHERE slug = 'acme'")).Split('$');

        Assert.Equal(["", "argon2id", "v=19", "m=19456,t=2,p=1"], password[..4]);
        Assert.Equal(Argon2("local-only-acme", Convert.FromBase64String(Pad(password[4]))), Pad(password[5]));

        Assert.Equal(
            [Convert.ToHexStringLower(SHA256.HashData("local-only-secret-of-the-acme-sample-app"u8))],
            await TestDatabase.QueryAsync(
                database.ProviderSuperuser,
                "SELECT encode(secret_hash, 'hex') FROM clients c JOIN tenants t ON t.id = c.tenant_id WHERE slug = 'acme'"));
    }

    [Fact]
    public void Expects_the_password_hash_that_other_libraries_create()
    {
        // Created with argon2-cffi 25.1.0, from the password in UTF-8.
        byte[] salt = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];

        Assert.Equal("543j9FvnrHEstOzlLREqwX0HR7W/2zWZupznXkvsXBg=", Argon2("a pässword with äccents", salt));
    }

    private static string Argon2(string password, byte[] salt) =>
        Convert.ToBase64String(PasswordBasedKeyDerivationAlgorithm
            .Argon2id(new Argon2Parameters { MemorySize = 19456, NumberOfPasses = 2, DegreeOfParallelism = 1 })
            .DeriveBytes(Encoding.UTF8.GetBytes(password), salt, 32));

    [Fact]
    public async Task Stores_private_keys_encrypted_for_their_tenant()
    {
        var protector = new SigningKeyProtector(SigningKeyProtector.SampleMasterKey);
        var keys = await TestDatabase.QueryAsync(
            database.ProviderSuperuser,
            """
            SELECT tenant_id, kid, encode(public_key, 'base64'), encode(private_key_encrypted, 'base64')
            FROM signing_keys
            """);

        Assert.True(keys.Count >= 2);
        Assert.All(keys, key =>
        {
            var columns = key.Split('|');
            var encrypted = Convert.FromBase64String(columns[3]);
            using var rsa = RSA.Create();

            Assert.ThrowsAny<CryptographicException>(() => rsa.ImportPkcs8PrivateKey(encrypted, out _));

            rsa.ImportPkcs8PrivateKey(
                protector.Decrypt(encrypted, Guid.Parse(columns[0]), Guid.Parse(columns[1])), out _);

            Assert.Equal(2048, rsa.KeySize);
            Assert.Equal(Convert.FromBase64String(columns[2]), rsa.ExportSubjectPublicKeyInfo());
        });
    }

    [Theory]
    [InlineData("short password", """{ "Slug": "bad", "Name": "Bad", "Users": [ { "Email": "a@b.example", "Name": "A", "Password": "too_short_pass" } ] }""", "15")]
    [InlineData("short secret", """{ "Slug": "bad", "Name": "Bad", "Clients": [ { "ClientId": "app", "Type": "Confidential", "Secret": "too_short_secret_with_31_chars_" } ] }""", "32")]
    [InlineData("public without PKCE", """{ "Slug": "bad", "Name": "Bad", "Clients": [ { "ClientId": "app", "Type": "Public", "RequirePkce": false } ] }""", "PKCE")]
    [InlineData("no client type", """{ "Slug": "bad", "Name": "Bad", "Clients": [ { "ClientId": "app" } ] }""", "Type")]
    [InlineData("misspelled setting", """{ "Slug": "bad", "Name": "Bad", "Clients": [ { "ClientId": "app", "Type": "Public", "RequirePkse": false } ] }""", "RequirePkse")]
    [InlineData("invalid slug", """{ "Slug": "Bad", "Name": "Bad" }""", "Slug")]
    public async Task Rejects_invalid_data_and_creates_nothing(string problem, string tenant, string expected)
    {
        var file = Path.GetTempFileName();
        await File.WriteAllTextAsync(
            file, $$"""{ "Tenants": [ {{tenant}} ] }""", Encoding.UTF8, TestContext.Current.CancellationToken);
        var settings = database.SeedSettings;
        settings["SeedFile"] = file;

        var (exitCode, output) = await WorkerProcess.RunAsync(settings, "seed");
        File.Delete(file);

        Assert.True(exitCode != 0, problem);
        Assert.Contains(expected, output);
        Assert.DoesNotContain("too_short", output);
        Assert.Empty(await TestDatabase.QueryAsync(
            database.ProviderSuperuser, "SELECT slug FROM tenants WHERE lower(slug) = 'bad'"));
    }

    private static string Pad(string base64) => base64.PadRight((base64.Length + 3) / 4 * 4, '=');
}
