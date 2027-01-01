using IdentityProvider.Infrastructure;
using IdentityProvider.Infrastructure.Health;

namespace IdentityProvider.Server;

public sealed class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddInfrastructure(builder.Configuration);

        var app = builder.Build();
        app.MapHealthEndpoints();

        app.Run();
    }
}
