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

    public string Owner => ConnectionString("identity_owner");

    public string Server => ConnectionString("identity_server");

    public string Api => ConnectionString("identity_api");

    public string Worker => ConnectionString("identity_worker");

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

    private string ConnectionString(string user) => new NpgsqlConnectionStringBuilder(Superuser)
    {
        Database = "identity_provider",
        Username = user,
        Password = Password
    }.ConnectionString;
}
