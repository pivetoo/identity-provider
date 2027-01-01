using IdentityProvider.Infrastructure;

namespace IdentityProvider.Worker;

public sealed class Program
{
    public static void Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddInfrastructure(builder.Configuration);

        builder.Build().Run();
    }
}
