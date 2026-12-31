using IdentityProvider.Infrastructure.Health;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace IdentityProvider.Infrastructure;

public static class DependencyInjection
{
    public const string ReadinessTag = "ready";

    private const string PostgresSetting = "ConnectionStrings:Postgres";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var dataSource = CreateDataSource(configuration[PostgresSetting]);

        // Registered through a factory so that the container disposes it.
        services.AddSingleton(_ => dataSource);
        services.AddSingleton<PostgresHealthCheck>();

        services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgres", tags: [ReadinessTag], timeout: PostgresHealthCheck.Timeout);

        return services;
    }

    private static NpgsqlDataSource CreateDataSource(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException($"Setting '{PostgresSetting}' is required.");
        }

        try
        {
            return NpgsqlDataSource.Create(connectionString);
        }
        catch (Exception)
        {
            // The original error can quote part of the password, so it is not included.
            throw new InvalidOperationException(
                $"Setting '{PostgresSetting}' is not a valid connection string. Values with special characters need quotes.");
        }
    }
}
