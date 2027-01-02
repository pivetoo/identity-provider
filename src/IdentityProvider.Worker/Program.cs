using IdentityProvider.Infrastructure;
using IdentityProvider.Infrastructure.Keys;
using IdentityProvider.Worker.Emails;

namespace IdentityProvider.Worker;

public sealed class Program
{
    public static async Task Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);

        // Each command only asks for the settings that it uses.
        switch (args)
        {
            case []:
                builder.Services.AddWorker(builder.Configuration, builder.Environment);
                break;
            case ["seed"]:
                builder.Services.AddInfrastructure(builder.Configuration);
                builder.Services.AddSigningKeyProtector(builder.Configuration, builder.Environment);
                break;
            case ["migrate"] or ["mail", "test", "--tenant", _, "--to", _]:
                builder.Services.AddInfrastructure(builder.Configuration);
                break;
            default:
                throw new ArgumentException(
                    "Unknown command. Use 'migrate', 'seed', 'mail test --tenant <slug> --to <address>', "
                    + "or no arguments to run the worker.");
        }

        using var host = builder.Build();

        await (args switch
        {
            ["migrate"] => host.Services.MigrateDatabaseAsync(),
            ["seed"] => host.Services.SeedDatabaseAsync(),
            [_, _, _, var tenant, _, var recipient] => TestEmail.QueueAsync(host.Services, tenant, recipient),
            _ => host.RunAsync()
        });
    }
}
