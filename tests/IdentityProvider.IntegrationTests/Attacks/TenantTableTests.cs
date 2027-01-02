using IdentityProvider.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace IdentityProvider.IntegrationTests.Attacks;

/// <summary>Attack 5: query tenant tables without a tenant, or write rows that belong to another tenant.</summary>
[Collection(nameof(TestDatabase))]
[Trait("Requires", "Docker")]
public class TenantTableTests(TestDatabase database) : IAsyncLifetime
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
        { "identity_worker", "emails" },
        { "identity_owner", "users" },
        { "identity_owner", "clients" },
        { "identity_owner", "client_uris" },
        { "identity_owner", "signing_keys" },
        { "identity_owner", "emails" }
    };

    /// <summary>The seed creates no e-mails, so each tenant gets one here, already sent.</summary>
    public async ValueTask InitializeAsync() => await TestDatabase.ExecuteAsync(
        database.ProviderSuperuser,
        """
        INSERT INTO emails (id, tenant_id, kind, recipient, attempts, sent_at, created_at)
        SELECT uuidv7(), id, 'test', 'isolation@example.com', 1, now(), now() FROM tenants
        """);

    public async ValueTask DisposeAsync() => await TestDatabase.ExecuteAsync(
        database.ProviderSuperuser, "DELETE FROM emails WHERE recipient = 'isolation@example.com'");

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
        await using var server = new WebProcessFactory<Server.Program>(
            new NpgsqlConnectionStringBuilder(database.As("identity_server"))
            {
                MaxPoolSize = 1,
                NoResetOnClose = true
            }.ConnectionString);
        await using var scope = server.Services.CreateAsyncScope();
        var tenants = scope.ServiceProvider.GetRequiredService<TenantDatabase>();
        var context = scope.ServiceProvider.GetRequiredService<ProviderDbContext>();
        var cancellation = TestContext.Current.CancellationToken;
        var acme = await tenants.FindTenantAsync("acme", cancellation);

        Assert.Equal(1, await tenants.InTenantAsync(acme!.Id, db => db.Users.CountAsync(cancellation), cancellation));
        Assert.Equal(0, await context.Users.CountAsync(cancellation));
    }

    [Fact]
    public async Task A_row_loaded_for_one_tenant_is_not_found_by_another()
    {
        // FindAsync answers from memory when the row was already loaded, without asking the database.
        await using var server = new WebProcessFactory<Server.Program>(database.As("identity_server"));
        await using var scope = server.Services.CreateAsyncScope();
        var tenants = scope.ServiceProvider.GetRequiredService<TenantDatabase>();
        var context = scope.ServiceProvider.GetRequiredService<ProviderDbContext>();
        var cancellation = TestContext.Current.CancellationToken;
        var acme = await tenants.FindTenantAsync("acme", cancellation);
        var globex = await tenants.FindTenantAsync("globex", cancellation);

        var maria = await tenants.InTenantAsync(acme!.Id, db => db.Users.SingleAsync(cancellation), cancellation);

        Assert.Null(await tenants.InTenantAsync(
            globex!.Id, db => db.Users.FindAsync([maria.Id], cancellation).AsTask(), cancellation));
        Assert.Null(await context.Users.FindAsync([maria.Id], cancellation));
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
            INSERT INTO users (id, tenant_id, email, name, password_hash, active)
            SELECT uuidv7(), id, 'mallory@example.com', 'Mallory', 'hash', true FROM tenants WHERE slug = '{tenant}'
            """;

        Assert.Equal(1, await database.TryAsync("identity_api", "acme", Insert("acme")));

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => database.TryAsync("identity_api", "acme", Insert("globex")));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task An_email_cannot_be_queued_for_another_tenant()
    {
        static string Insert(string tenant) =>
            $"""
            INSERT INTO emails (id, tenant_id, kind, recipient, attempts, next_attempt_at, created_at)
            SELECT uuidv7(), id, 'test', 'mallory@example.com', 0, now(), now() FROM tenants WHERE slug = '{tenant}'
            """;

        Assert.Equal(1, await database.TryAsync("identity_server", "acme", Insert("acme")));

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => database.TryAsync("identity_server", "acme", Insert("globex")));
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
