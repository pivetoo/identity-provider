using Npgsql;

namespace IdentityProvider.IntegrationTests.Attacks;

/// <summary>Attack 5: query tenant tables without a tenant, or write rows that belong to another tenant.</summary>
[Collection(nameof(TestDatabase))]
[Trait("Requires", "Docker")]
public class TenantTableTests(TestDatabase database)
{
    public static TheoryData<string, string> ReadableTables => new()
    {
        { "identity_server", "users" },
        { "identity_server", "clients" },
        { "identity_server", "client_uris" },
        { "identity_server", "signing_keys" },
        { "identity_api", "users" },
        { "identity_api", "signing_keys" },
        { "identity_worker", "users" },
        { "identity_worker", "signing_keys" },
        { "identity_owner", "users" },
        { "identity_owner", "clients" },
        { "identity_owner", "client_uris" },
        { "identity_owner", "signing_keys" }
    };

    [Theory]
    [MemberData(nameof(ReadableTables))]
    public async Task Without_a_tenant_there_are_no_rows(string role, string table)
    {
        Assert.Equal(0, await database.TryAsync(role, tenant: null, $"SELECT tenant_id FROM {table}"));
        Assert.Equal(0, await database.TryAsync(
            role, tenant: null, $"SET LOCAL identity.tenant_id = ''; SELECT tenant_id FROM {table}"));
    }

    [Theory]
    [MemberData(nameof(ReadableTables))]
    public async Task With_a_tenant_there_are_only_its_rows(string role, string table)
    {
        const string ofAcme = "tenant_id = (SELECT id FROM tenants WHERE slug = 'acme')";

        Assert.NotEqual(0, await database.TryAsync(role, "acme", $"SELECT tenant_id FROM {table} WHERE {ofAcme}"));
        Assert.Equal(0, await database.TryAsync(role, "acme", $"SELECT tenant_id FROM {table} WHERE NOT ({ofAcme})"));
    }

    [Fact]
    public async Task A_pooled_connection_does_not_carry_the_tenant_to_its_next_use()
    {
        // One connection, and without the cleanup that the driver does when a connection returns to the pool.
        var pool = new NpgsqlConnectionStringBuilder(database.As("identity_server"))
        {
            MaxPoolSize = 1,
            NoResetOnClose = true
        }.ConnectionString;

        var first = await TestDatabase.QueryAsync(
            pool,
            """
            BEGIN;
            SELECT set_config('identity.tenant_id', id::text, true) FROM tenants WHERE slug = 'acme';
            COMMIT;
            """);
        var second = await TestDatabase.QueryAsync(
            pool, "SELECT count(*), current_setting('identity.tenant_id', true) FROM users");

        Assert.Single(first);
        Assert.Equal(["0|"], second);
    }

    [Theory]
    [InlineData("acme", 1)]
    [InlineData("globex", 0)]
    public async Task Changes_only_reach_rows_of_the_current_tenant(string owner, int expected) =>
        Assert.Equal(expected, await database.TryAsync(
            "identity_api", "acme",
            $"UPDATE users SET active = false WHERE tenant_id = (SELECT id FROM tenants WHERE slug = '{owner}')"));

    [Fact]
    public async Task A_row_cannot_be_created_in_another_tenant()
    {
        static string Insert(string tenant) =>
            $"""
            INSERT INTO users (id, tenant_id, email, email_verified, name, password_hash, active)
            SELECT uuidv7(), id, 'mallory@example.com', false, 'Mallory', 'hash', true FROM tenants WHERE slug = '{tenant}'
            """;

        Assert.Equal(1, await database.TryAsync("identity_api", "acme", Insert("acme")));

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => database.TryAsync("identity_api", "acme", Insert("globex")));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task A_row_cannot_reference_a_row_of_another_tenant()
    {
        // Foreign keys ignore row-level security, so only a key that includes the tenant can refuse this.
        async Task<string> InsertAsync(string tenant) =>
            $"""
            INSERT INTO client_uris (tenant_id, client_id, kind, uri)
            SELECT id, '{await ClientOfAsync(tenant)}', 'redirect', 'https://evil.example/' FROM tenants WHERE slug = 'acme'
            """;

        Assert.Equal(1, await database.TryAsync("identity_owner", "acme", await InsertAsync("acme")));

        var insert = await InsertAsync("globex");
        var error = await Assert.ThrowsAsync<PostgresException>(
            () => database.TryAsync("identity_owner", "acme", insert));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, error.SqlState);
    }

    private async Task<string> ClientOfAsync(string tenant) => Assert.Single(await TestDatabase.QueryAsync(
        database.ProviderSuperuser,
        $"SELECT c.id FROM clients c JOIN tenants t ON t.id = c.tenant_id WHERE slug = '{tenant}'"));
}
