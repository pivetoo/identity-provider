using IdentityProvider.Infrastructure;
using IdentityProvider.Infrastructure.Keys;

namespace IdentityProvider.Worker;

public sealed class Program
{
    public static async Task Main(string[] args)
    {
        if (args is not ([] or ["migrate"] or ["seed"]))
        {
            throw new ArgumentException("Unknown command. Use 'migrate', 'seed', or no arguments to run the worker.");
        }

        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddInfrastructure(builder.Configuration);

        if (args is not ["migrate"])
        {
            builder.Services.AddSigningKeyProtector(builder.Configuration, builder.Environment);
        }

        using var host = builder.Build();

        await (args switch
        {
            ["migrate"] => host.Services.MigrateDatabaseAsync(),
            ["seed"] => host.Services.SeedDatabaseAsync(),
            _ => host.RunAsync()
        });
    }
}
