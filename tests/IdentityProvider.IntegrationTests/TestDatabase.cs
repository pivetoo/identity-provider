using IdentityProvider.Infrastructure.Keys;
using Npgsql;
using Testcontainers.PostgreSql;

namespace IdentityProvider.IntegrationTests;

[CollectionDefinition(nameof(TestDatabase))]
public sealed class TestDatabaseCollection : ICollectionFixture<TestDatabase>;

/// <summary>A database prepared by the real commands. Its owner is not a superuser, so no rule is skipped.</summary>
public sealed class TestDatabase : IAsyncLifetime
{
    private const string Password = "test";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();

    public string Superuser => _postgres.GetConnectionString();

    /// <summary>Sees every row, so it is used only to check what was stored.</summary>
    public string ProviderSuperuser => new NpgsqlConnectionStringBuilder(Superuser)
    {
        Database = "identity_provider"
    }.ConnectionString;

    public string Owner => As("identity_owner");

    public Dictionary<string, string?> MigrateSettings => new()
    {
        ["ConnectionStrings:Postgres"] = Owner,
        ["RolePasswords:Server"] = Password,
        ["RolePasswords:Api"] = Password,
        ["RolePasswords:Worker"] = Password
    };

    public Dictionary<string, string?> SeedSettings => new()
    {
        ["ConnectionStrings:Postgres"] = Owner,
        ["DOTNET_ENVIRONMENT"] = "Development",
        ["MasterKey"] = SigningKeyProtector.SampleMasterKey,
        ["SeedFile"] = Path.Combine(AppContext.BaseDirectory, "seed.json")
    };

    /// <summary>The settings of a running Worker, which connects with its own role.</summary>
    public Dictionary<string, string?> WorkerSettings(int mailPort) => new()
    {
        ["ConnectionStrings:Postgres"] = As("identity_worker"),
        ["DOTNET_ENVIRONMENT"] = "Development",
        ["MasterKey"] = SigningKeyProtector.SampleMasterKey,
        ["Mail:Host"] = "127.0.0.1",
        ["Mail:Port"] = mailPort.ToString(),
        ["Mail:Security"] = "None",
        ["Mail:From"] = "no-reply@example.com"
    };

    public string As(string role) => new NpgsqlConnectionStringBuilder(Superuser)
    {
        Database = "identity_provider",
        Username = role,
        Password = Password
    }.ConnectionString;

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();

        await ExecuteAsync(Superuser, $"CREATE ROLE identity_owner LOGIN CREATEROLE PASSWORD '{Password}'");
        await ExecuteAsync(Superuser, "CREATE DATABASE identity_provider OWNER identity_owner");

        foreach (var (command, settings) in new[] { ("migrate", MigrateSettings), ("seed", SeedSettings) })
        {
            var (exitCode, output) = await WorkerProcess.RunAsync(settings, command);
            Assert.True(exitCode == 0, output);
        }
    }

    public async ValueTask DisposeAsync() => await _postgres.DisposeAsync();

    /// <summary>Queues an e-mail that is already due, with the role that the Server uses.</summary>
    public Task QueueEmailAsync(string tenant, string recipient, string kind = "test") => ExecuteAsync(
        As("identity_server"),
        $"""
        BEGIN;
        SELECT set_config('identity.tenant_id', id::text, true) FROM tenants WHERE slug = '{tenant}';
        INSERT INTO emails (id, tenant_id, kind, recipient, attempts, next_attempt_at, created_at)
        SELECT uuidv7(), id, '{kind}', '{recipient}', 0, now() - interval '1 minute', now() - interval '1 minute'
        FROM tenants WHERE slug = '{tenant}';
        COMMIT;
        """);

    public static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public static async Task<List<string>> QueryAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();

        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(reader.GetValue)));
        }

        return rows;
    }

    /// <summary>
    /// Runs the statement in a transaction that is always undone. Returns the number of rows that it read or changed.
    /// </summary>
    public async Task<int> TryAsync(string role, string? tenant, string sql)
    {
        await using var connection = new NpgsqlConnection(As(role));
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        if (tenant is not null)
        {
            await using var name = new NpgsqlCommand(
                "SELECT set_config('identity.tenant_id', id::text, true) FROM tenants WHERE slug = $1", connection)
            {
                Parameters = { new() { Value = tenant } }
            };
            await name.ExecuteNonQueryAsync();
        }

        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();

        var rows = 0;
        while (await reader.ReadAsync())
        {
            rows++;
        }

        await reader.CloseAsync();
        return Math.Max(rows, reader.RecordsAffected);
    }
}
