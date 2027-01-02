using IdentityProvider.Worker.Emails;
using Npgsql;

namespace IdentityProvider.IntegrationTests;

[Collection(nameof(TestDatabase))]
[Trait("Requires", "Docker")]
public class EmailCleanupTests(TestDatabase database) : IAsyncLifetime
{
    private const string Remaining = "SELECT recipient FROM emails ORDER BY 1";

    /// <summary>In each tenant, one row that is old enough and one that is not. Old rows go even if never sent.</summary>
    public async ValueTask InitializeAsync() => await TestDatabase.ExecuteAsync(
        database.ProviderSuperuser,
        """
        DELETE FROM emails;
        INSERT INTO emails (id, tenant_id, kind, recipient, attempts, next_attempt_at, sent_at, created_at)
        SELECT uuidv7(), id, 'test', slug || '-old-sent@example.com', 1, NULL, now(), now() - interval '24 hours 5 minutes'
        FROM tenants WHERE slug IN ('acme', 'globex')
        UNION ALL
        SELECT uuidv7(), id, 'test', slug || '-old-waiting@example.com', 0, now(), NULL, now() - interval '24 hours 5 minutes'
        FROM tenants WHERE slug IN ('acme', 'globex')
        UNION ALL
        SELECT uuidv7(), id, 'test', slug || '-recent@example.com', 1, NULL, now(), now() - interval '23 hours 55 minutes'
        FROM tenants WHERE slug IN ('acme', 'globex')
        """);

    public async ValueTask DisposeAsync() =>
        await TestDatabase.ExecuteAsync(database.ProviderSuperuser, "DELETE FROM emails");

    [Fact]
    public async Task Rows_are_deleted_after_24_hours_in_every_tenant()
    {
        using var worker = new TestWorker(database.WorkerSettings(mailPort: 1));

        await worker.Get<EmailCleanup>().RunOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            ["acme-recent@example.com", "globex-recent@example.com"],
            await TestDatabase.QueryAsync(database.ProviderSuperuser, Remaining));
        Assert.Empty(worker.Logs);
    }

    [Fact]
    public async Task Only_one_worker_deletes_at_a_time()
    {
        using var worker = new TestWorker(database.WorkerSettings(mailPort: 1));

        await using (var other = new NpgsqlConnection(database.As("identity_worker")))
        {
            await other.OpenAsync(TestContext.Current.CancellationToken);
            await using var hold = new NpgsqlCommand($"SELECT pg_advisory_lock({EmailCleanup.LockId})", other);
            await hold.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

            await worker.Get<EmailCleanup>().RunOnceAsync(TestContext.Current.CancellationToken);
            Assert.Equal(6, (await TestDatabase.QueryAsync(database.ProviderSuperuser, Remaining)).Count);

            await using var release = new NpgsqlCommand($"SELECT pg_advisory_unlock({EmailCleanup.LockId})", other);
            await release.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        await worker.Get<EmailCleanup>().RunOnceAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, (await TestDatabase.QueryAsync(database.ProviderSuperuser, Remaining)).Count);
    }
}
