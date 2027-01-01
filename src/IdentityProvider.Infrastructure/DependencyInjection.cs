using IdentityProvider.Infrastructure.Health;
using IdentityProvider.Infrastructure.Persistence;
using IdentityProvider.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace IdentityProvider.Infrastructure;

public static class DependencyInjection
{
    private const string PostgresSetting = "ConnectionStrings:Postgres";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var dataSource = CreateDataSource(configuration.GetRequiredSetting(PostgresSetting));

        services.AddSingleton(TimeProvider.System);
        // Registered through a factory so that the container disposes it.
        services.AddSingleton(_ => dataSource);
        services.AddSingleton<PostgresHealthCheck>();

        services.AddDbContext<ProviderDbContext>(options =>
        {
            options.UseNpgsql(dataSource, postgres => postgres.MigrationsHistoryTable("migrations_history"));
            ProviderDbContext.ConfigureModel(options);
        });
        services.AddScoped<TenantDatabase>();
        // A failed command already throws. The first migration always logs one, when it looks for its own history.
        services.AddLogging(logging =>
            logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.None));

        services.AddHealthChecks().AddCheck<PostgresHealthCheck>(
            "postgres", tags: [HealthEndpoints.ReadinessTag], timeout: PostgresHealthCheck.Timeout);

        return services;
    }

    /// <summary>Creates the process roles and updates the tables. Needs the connection of the owner.</summary>
    public static async Task MigrateDatabaseAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var context = scope.ServiceProvider.GetRequiredService<ProviderDbContext>();

        var serverPassword = configuration.GetRequiredSetting("RolePasswords:Server");
        var apiPassword = configuration.GetRequiredSetting("RolePasswords:Api");
        var workerPassword = configuration.GetRequiredSetting("RolePasswords:Worker");

        await ProcessRoles.EnsureAsync(context, ProcessRoles.Server, serverPassword);
        await ProcessRoles.EnsureAsync(context, ProcessRoles.Api, apiPassword);
        await ProcessRoles.EnsureAsync(context, ProcessRoles.Worker, workerPassword);
        await context.Database.MigrateAsync();
    }

    /// <summary>Creates what is missing from the file in the SeedFile setting. Needs the connection of the owner.</summary>
    public static async Task SeedDatabaseAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var file = scope.ServiceProvider.GetRequiredService<IConfiguration>().GetRequiredSetting("SeedFile");
        var tenants = new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(file)).Build()
            .GetRequiredSection("Tenants").Get<SeedTenant[]>(options => options.ErrorOnUnknownConfiguration = true);

        var seeder = ActivatorUtilities.CreateInstance<Seeder>(scope.ServiceProvider);
        foreach (var tenant in tenants ?? [])
        {
            await seeder.SeedAsync(tenant, CancellationToken.None);
        }
    }

    internal static string GetRequiredSetting(this IConfiguration configuration, string name) =>
        configuration[name] is { } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"Setting '{name}' is required.");

    private static NpgsqlDataSource CreateDataSource(string connectionString)
    {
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
