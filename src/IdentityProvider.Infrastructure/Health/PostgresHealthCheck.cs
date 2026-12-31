using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace IdentityProvider.Infrastructure.Health;

/// <summary>
/// Simultaneous checks share one query. The endpoint is public, so a query per request
/// would let anyone use up the database connections. Must be registered as a singleton.
/// </summary>
internal sealed class PostgresHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    private readonly Lock _lock = new();
    private Task _runningQuery = Task.CompletedTask;

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        Task query;
        lock (_lock)
        {
            if (_runningQuery.IsCompleted)
            {
                _runningQuery = QueryAsync();
            }

            query = _runningQuery;
        }

        // Npgsql ignores cancellation while a connection is opening, so the wait is cancelled here instead.
        await query.WaitAsync(cancellationToken);

        return HealthCheckResult.Healthy();
    }

    private async Task QueryAsync()
    {
        // Leaves the lock before doing any work.
        await Task.Yield();

        using var cancellation = new CancellationTokenSource(Timeout);
        await using var command = dataSource.CreateCommand("SELECT 1");
        await command.ExecuteScalarAsync(cancellation.Token);
    }
}
