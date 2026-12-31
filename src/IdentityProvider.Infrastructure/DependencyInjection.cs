using IdentityProvider.Infrastructure.Health;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace IdentityProvider.Infrastructure;

public static class DependencyInjection
{
    public const string ReadinessTag = "ready";

    private static readonly TimeSpan HealthCheckTimeout = TimeSpan.FromSeconds(3);

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var postgres = GetRequiredConnectionString(configuration, "Postgres");

        services.AddSingleton(_ => NpgsqlDataSource.Create(postgres));

        services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgres", tags: [ReadinessTag], timeout: HealthCheckTimeout);

        return services;
    }

    private static string GetRequiredConnectionString(IConfiguration configuration, string name)
    {
        var value = configuration.GetConnectionString(name);

        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"Setting 'ConnectionStrings:{name}' is required.")
            : value;
    }
}
