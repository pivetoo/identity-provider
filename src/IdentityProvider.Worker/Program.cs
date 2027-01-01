using IdentityProvider.Infrastructure;

namespace IdentityProvider.Worker;

public sealed class Program
{
    public static async Task Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddInfrastructure(builder.Configuration);

        using var host = builder.Build();

        switch (args)
        {
            case []:
                await host.RunAsync();
                break;
            case ["migrate"]:
                await host.Services.MigrateDatabaseAsync();
                break;
            default:
                throw new ArgumentException("Unknown command. Use 'migrate', or no arguments to run the worker.");
        }
    }
}
