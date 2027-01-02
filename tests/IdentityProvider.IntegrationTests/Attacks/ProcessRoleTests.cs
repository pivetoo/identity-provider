using Npgsql;

namespace IdentityProvider.IntegrationTests.Attacks;

/// <summary>Attack 27: use the database role of one process to do another's job.</summary>
[Collection(nameof(TestDatabase))]
[Trait("Requires", "Docker")]
public class ProcessRoleTests(TestDatabase database)
{
    private const string Server = "identity_server";
    private const string Api = "identity_api";
    private const string Worker = "identity_worker";
    private const string Owner = "identity_owner";

    private const string ReadPrivateKeys = "SELECT private_key_encrypted FROM signing_keys";
    private const string ReadPasswords = "SELECT password_hash FROM users";
    private const string ReadClientSecrets = "SELECT secret_hash FROM clients";
    private const string CreateUser =
        """
        INSERT INTO users (id, tenant_id, email, name, password_hash, active)
        SELECT uuidv7(), id, 'mallory@example.com', 'Mallory', 'hash', true FROM tenants WHERE slug = 'acme'
        """;
    private const string CreateVerifiedUser =
        """
        INSERT INTO users (id, tenant_id, email, email_verified, name, password_hash, active)
        SELECT uuidv7(), id, 'mallory@example.com', true, 'Mallory', 'hash', true FROM tenants WHERE slug = 'acme'
        """;
    private const string CreateClient =
        """
        INSERT INTO clients (id, tenant_id, client_id, type, require_pkce, grant_types, scopes, active)
        SELECT uuidv7(), id, 'mallory', 'public', true, '{}', '{}', true FROM tenants WHERE slug = 'acme'
        """;
    private const string CreateKey =
        """
        INSERT INTO signing_keys (kid, tenant_id, public_key, private_key_encrypted, status, activates_at)
        SELECT uuidv7(), id, '', '', 'pending', now() FROM tenants WHERE slug = 'acme'
        """;
    private const string ReplaceKey = "UPDATE signing_keys SET status = 'retired', retired_at = now()";
    private const string ReadEmails = "SELECT count(recipient) FROM emails";
    private const string QueueEmail =
        """
        INSERT INTO emails (id, tenant_id, kind, recipient, attempts, next_attempt_at, created_at)
        SELECT uuidv7(), id, 'password_reset', 'maria@example.com', 0, now(), now() FROM tenants WHERE slug = 'acme'
        """;
    private const string CreateTenant = "INSERT INTO tenants (id, slug, name) VALUES (uuidv7(), 'mallory', 'Mallory')";

    /// <summary>A statement, who can run it, and who must not be able to.</summary>
    public static TheoryData<string, string, string[]> Jobs => new()
    {
        { ReadPrivateKeys, Server, [Api] },
        { ReadPrivateKeys, Worker, [Api] },
        { ReadPasswords, Server, [Api, Worker] },
        { ReadClientSecrets, Server, [Api, Worker] },
        { CreateUser, Api, [Server, Worker] },
        { CreateVerifiedUser, Owner, [Server, Api, Worker] },
        { CreateClient, Owner, [Server, Api, Worker] },
        { CreateKey, Worker, [Server, Api] },
        { ReplaceKey, Worker, [Server, Api] },
        { ReadEmails, Worker, [Server, Api] },
        { QueueEmail, Server, [Api] },
        { QueueEmail, Worker, [Api] },
        { CreateTenant, Owner, [Server, Api, Worker] }
    };

    [Theory]
    [MemberData(nameof(Jobs))]
    public async Task A_process_cannot_do_the_job_of_another(string sql, string allowed, string[] denied)
    {
        Assert.Equal(1, await database.TryAsync(allowed, "acme", sql));

        foreach (var role in denied)
        {
            await AssertDeniedAsync(role, sql);
        }
    }

    [Theory]
    [InlineData("ALTER TABLE users DISABLE ROW LEVEL SECURITY")]
    [InlineData("DROP POLICY tenant_isolation ON users")]
    [InlineData("SET LOCAL row_security = off; SELECT id FROM users")]
    [InlineData("SET LOCAL ROLE identity_owner")]
    [InlineData("SET LOCAL ROLE identity_server")]
    [InlineData("CREATE TABLE copied (id uuid)")]
    [InlineData("TRUNCATE users")]
    [InlineData("SELECT * FROM migrations_history")]
    public Task A_process_cannot_turn_isolation_off(string sql) => AssertDeniedAsync(Api, sql);

    [Fact]
    public async Task Permissions_are_exactly_the_listed_ones()
    {
        // A new permission fails this test until it is added here.
        string[] expected =
        [
            "identity_api INSERT users(id, tenant_id, email, name, password_hash, active)",
            "identity_api SELECT signing_keys(kid, tenant_id, public_key, status, activates_at, retired_at)",
            "identity_api SELECT tenants",
            "identity_api SELECT users(id, tenant_id, email, email_verified, name, active)",
            "identity_api UPDATE users(password_hash, active)",
            "identity_server INSERT emails",
            "identity_server SELECT client_uris",
            "identity_server SELECT clients",
            "identity_server SELECT signing_keys",
            "identity_server SELECT tenants",
            "identity_server SELECT users",
            "identity_server UPDATE users(email_verified, password_hash)",
            "identity_worker DELETE emails",
            "identity_worker DELETE signing_keys",
            "identity_worker INSERT emails",
            "identity_worker INSERT signing_keys",
            "identity_worker SELECT emails",
            "identity_worker SELECT signing_keys",
            "identity_worker SELECT tenants",
            "identity_worker SELECT users(id, tenant_id, email, active)",
            "identity_worker UPDATE emails(attempts, next_attempt_at, sent_at)",
            "identity_worker UPDATE signing_keys(status, activates_at, retired_at)"
        ];

        var permissions = await TestDatabase.QueryAsync(
            database.Owner,
            """
            SELECT grantee::regrole || ' ' || privilege_type || ' ' || relname
            FROM pg_class, aclexplode(relacl)
            WHERE relnamespace::regnamespace::text !~ '^(pg_|information_schema$)' AND grantee <> relowner
            UNION ALL
            SELECT grantee::regrole || ' ' || privilege_type || ' ' || relname || '(' || string_agg(attname, ', ' ORDER BY attnum) || ')'
            FROM pg_class JOIN pg_attribute ON attrelid = pg_class.oid, aclexplode(attacl)
            WHERE relnamespace::regnamespace::text !~ '^(pg_|information_schema$)'
            GROUP BY grantee, privilege_type, relname
            """);

        Assert.Equal(expected, permissions.Order(StringComparer.Ordinal));
    }

    private async Task AssertDeniedAsync(string role, string sql)
    {
        var error = await Record.ExceptionAsync(() => database.TryAsync(role, "acme", sql));

        Assert.True(
            error is PostgresException { SqlState: PostgresErrorCodes.InsufficientPrivilege },
            $"{role} could run this, or failed for another reason: {sql} ({error?.Message})");
    }
}
