using System.Diagnostics;
using IdentityProvider.Worker.Emails;
using Npgsql;

namespace IdentityProvider.IntegrationTests;

[Collection(nameof(TestDatabase))]
[Trait("Requires", "Docker")]
public class EmailDeliveryTests(TestDatabase database, MailServer mail) : IClassFixture<MailServer>, IAsyncLifetime
{
    private const string TestMessage =
        "Acme <no-reply@example.com>|Test e-mail from Acme|This message confirms that Acme can send e-mails.";

    public async ValueTask InitializeAsync() =>
        await TestDatabase.ExecuteAsync(database.ProviderSuperuser, "DELETE FROM emails");

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task An_email_queued_while_the_mail_server_is_down_arrives_when_it_returns()
    {
        const string recipient = "patient@example.com";
        using var worker = new TestWorker(database.WorkerSettings(mail.Port));

        await mail.StopAsync();
        await database.QueueEmailAsync("acme", recipient);
        await worker.SendAllAsync();
        Assert.Equal("1 attempts, waiting", await StateAsync(recipient));

        await mail.StartAsync();
        worker.Clock.Advance(TimeSpan.FromSeconds(59));
        await worker.SendAllAsync();
        Assert.Empty(await mail.ReceivedByAsync(recipient));

        worker.Clock.Advance(TimeSpan.FromSeconds(1));
        await worker.SendAllAsync();
        Assert.Equal([TestMessage], await mail.ReceivedByAsync(recipient));
        Assert.Equal("2 attempts, sent", await StateAsync(recipient));

        worker.Clock.Advance(TimeSpan.FromHours(2));
        await worker.SendAllAsync();
        Assert.Single(await mail.ReceivedByAsync(recipient));
    }

    [Fact]
    public async Task Workers_running_at_the_same_time_send_each_email_once()
    {
        var recipients = Enumerable.Range(1, 40).Select(number => $"crowd-{number}@example.com").ToArray();
        await Task.WhenAll(recipients.Select((recipient, index) =>
            database.QueueEmailAsync(index % 2 == 0 ? "acme" : "globex", recipient)));
        TestWorker[] workers = [.. Enumerable.Range(1, 4).Select(_ => new TestWorker(database.WorkerSettings(mail.Port)))];

        try
        {
            await Task.WhenAll(workers.Select(worker => worker.SendAllAsync()));

            var received = await Task.WhenAll(recipients.Select(mail.ReceivedByAsync));
            Assert.All(received, messages => Assert.Single(messages));
            Assert.All(workers, worker => Assert.Empty(worker.Logs));
        }
        finally
        {
            Array.ForEach(workers, worker => worker.Dispose());
        }
    }

    [Fact]
    public async Task An_email_that_another_worker_is_taking_is_skipped()
    {
        await database.QueueEmailAsync("acme", "taken@example.com");
        await database.QueueEmailAsync("acme", "free@example.com");
        using var worker = new TestWorker(database.WorkerSettings(mail.Port));

        await using var connection = new NpgsqlConnection(database.ProviderSuperuser);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using (await connection.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            await using var taken = new NpgsqlCommand(
                "SELECT 1 FROM emails WHERE recipient = 'taken@example.com' FOR UPDATE", connection);
            await taken.ExecuteScalarAsync(TestContext.Current.CancellationToken);

            await worker.SendAllAsync().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }

        Assert.Equal("1 attempts, sent", await StateAsync("free@example.com"));
        Assert.Equal("0 attempts, waiting", await StateAsync("taken@example.com"));
    }

    [Fact]
    public async Task An_email_that_always_fails_is_abandoned_and_logged()
    {
        const string recipient = "unlucky@example.com";
        await database.QueueEmailAsync("acme", recipient);
        using var worker = new TestWorker(database.WorkerSettings(mailPort: 1));

        foreach (var minutes in new[] { 0, 1, 5, 15, 60 })
        {
            Assert.EndsWith("waiting", await StateAsync(recipient));
            worker.Clock.Advance(TimeSpan.FromMinutes(minutes));
            await worker.SendAllAsync();
        }

        Assert.Equal("5 attempts, abandoned", await StateAsync(recipient));
        Assert.Equal(5, worker.Logs.Length);
        Assert.All(worker.Logs[..4], log => Assert.StartsWith("Warning: ", log));
        Assert.StartsWith("Error: ", worker.Logs[4]);
        Assert.Contains("abandoned", worker.Logs[4]);
    }

    [Fact]
    public async Task A_mail_server_that_never_answers_does_not_hold_the_queue()
    {
        using var silent = new BrokenMailServer(answers: false);
        await database.QueueEmailAsync("acme", "silence@example.com");
        using var worker = new TestWorker(database.WorkerSettings(silent.Port));

        var sending = worker.Get<EmailDispatcher>().RunOnceAsync(TestContext.Current.CancellationToken);
        await Task.WhenAny(silent.Connected, sending);
        worker.Clock.Advance(TimeSpan.FromSeconds(30));
        await sending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal("1 attempts, waiting", await StateAsync("silence@example.com"));
        Assert.Contains("30 seconds", Assert.Single(worker.Logs));
    }

    [Fact]
    public async Task An_accepted_email_is_not_sent_again_when_the_goodbye_fails()
    {
        using var rude = new BrokenMailServer(answers: true);
        await database.QueueEmailAsync("acme", "goodbye@example.com");
        using var worker = new TestWorker(database.WorkerSettings(rude.Port));

        await worker.SendAllAsync();

        Assert.Equal(1, rude.Accepted);
        Assert.Equal("1 attempts, sent", await StateAsync("goodbye@example.com"));
    }

    [Fact]
    public async Task A_sent_email_is_not_sent_again_when_the_database_connections_break()
    {
        using var server = new BrokenMailServer(answers: true)
        {
            OnReceived = () => TestDatabase.ExecuteAsync(
                database.ProviderSuperuser,
                "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE usename = 'identity_worker'")
        };
        await database.QueueEmailAsync("acme", "interrupted@example.com");
        using var worker = new TestWorker(database.WorkerSettings(server.Port));

        await worker.SendAllAsync();
        worker.Clock.Advance(TimeSpan.FromMinutes(1));
        await worker.SendAllAsync();

        Assert.Equal(1, server.Accepted);
        Assert.Equal("1 attempts, sent", await StateAsync("interrupted@example.com"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("StartTls")]
    [InlineData("Tls")]
    public async Task Nothing_is_sent_in_plain_text_unless_configured(string? security)
    {
        // This server offers no encryption, like one behind an attacker who removes the offer.
        using var plain = new BrokenMailServer(answers: true);
        await database.QueueEmailAsync("acme", "secret@example.com");
        var settings = database.WorkerSettings(plain.Port);
        settings["Mail:Security"] = security;
        using var worker = new TestWorker(settings);

        await worker.SendAllAsync();

        Assert.Equal(0, plain.Accepted);
        Assert.Equal("1 attempts, waiting", await StateAsync("secret@example.com"));
    }

    [Fact]
    public async Task An_email_that_cannot_be_written_does_not_stop_the_others()
    {
        // Nothing creates these two. The first has no text yet, and the second is not a valid address.
        await database.QueueEmailAsync("acme", "early@example.com", kind: "password_reset");
        await database.QueueEmailAsync("acme", "not an address");
        await database.QueueEmailAsync("acme", "later@example.com");
        await database.QueueEmailAsync("globex", "neighbor@example.com");
        using var worker = new TestWorker(database.WorkerSettings(mail.Port));

        await worker.SendAllAsync();

        Assert.Equal("1 attempts, waiting", await StateAsync("early@example.com"));
        Assert.Equal("1 attempts, waiting", await StateAsync("not an address"));
        Assert.Equal([TestMessage], await mail.ReceivedByAsync("later@example.com"));
        Assert.Equal(
            [TestMessage.Replace("Acme", "Globex")], await mail.ReceivedByAsync("neighbor@example.com"));
    }

    [Theory]
    [InlineData("-1", "now()", "now()")]
    [InlineData("5", "now()", "now()")]
    [InlineData("0", "'-infinity'", "now()")]
    [InlineData("0", "'0044-03-15 BC'", "now()")]
    [InlineData("0", "now()", "'200000-01-01'")]
    public async Task The_queue_refuses_a_row_that_the_worker_could_not_read(
        string attempts, string nextAttemptAt, string createdAt)
    {
        // A row like this would be first in line forever, and nothing else of its tenant would be sent.
        var error = await Assert.ThrowsAsync<PostgresException>(() => database.TryAsync(
            "identity_server", "acme",
            $"""
            INSERT INTO emails (id, tenant_id, kind, recipient, attempts, next_attempt_at, created_at)
            SELECT uuidv7(), id, 'test', 'mallory@example.com', {attempts}, {nextAttemptAt}, {createdAt}
            FROM tenants WHERE slug = 'acme'
            """));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
    }

    [Fact]
    public async Task The_test_command_queues_an_email_that_a_running_worker_delivers()
    {
        const string recipient = "operator@example.com";
        var settings = database.WorkerSettings(mail.Port);
        var commandSettings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = settings["ConnectionStrings:Postgres"]
        };

        var (exitCode, output) = await WorkerProcess.RunAsync(
            commandSettings, "mail", "test", "--tenant", "acme", "--to", recipient);
        Assert.True(exitCode == 0, output);
        Assert.Equal("0 attempts, waiting", await StateAsync(recipient));

        using var worker = WorkerProcess.Start(settings);
        try
        {
            var waited = Stopwatch.StartNew();
            while (await StateAsync(recipient) != "1 attempts, sent" && waited.Elapsed < TimeSpan.FromSeconds(30))
            {
                await Task.Delay(200, TestContext.Current.CancellationToken);
            }

            Assert.Equal([TestMessage], await mail.ReceivedByAsync(recipient));
        }
        finally
        {
            worker.Kill();
        }
    }

    [Theory]
    [InlineData("unknown", "maria@example.com", "unknown")]
    [InlineData("acme", "maria", "maria")]
    [InlineData("acme", "<maria@example.com>", "<maria@example.com>")]
    public async Task The_test_command_refuses_what_cannot_be_sent(string tenant, string recipient, string explanation)
    {
        var (exitCode, output) = await WorkerProcess.RunAsync(
            database.WorkerSettings(mail.Port), "mail", "test", "--tenant", tenant, "--to", recipient);

        Assert.NotEqual(0, exitCode);
        Assert.Contains($"'{explanation}'", output);
        Assert.Empty(await TestDatabase.QueryAsync(database.ProviderSuperuser, "SELECT id FROM emails"));
    }

    private async Task<string> StateAsync(string recipient) => Assert.Single(await TestDatabase.QueryAsync(
        database.ProviderSuperuser,
        $"""
        SELECT attempts || ' attempts, '
            || CASE WHEN sent_at IS NOT NULL THEN 'sent' WHEN next_attempt_at IS NULL THEN 'abandoned' ELSE 'waiting' END
        FROM emails WHERE recipient = '{recipient}'
        """));
}
