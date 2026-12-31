using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace IdentityProvider.Infrastructure.Health;

internal sealed class PostgresHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        // Npgsql ignores cancellation while a connection is opening, so the wait is cancelled here instead.
        await QueryAsync(cancellationToken).WaitAsync(cancellationToken);

        return HealthCheckResult.Healthy();
    }

    private async Task QueryAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT 1");
        await command.ExecuteScalarAsync(cancellationToken);
    }
}
