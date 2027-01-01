using IdentityProvider.Infrastructure;
using IdentityProvider.Infrastructure.Health;
using IdentityProvider.Infrastructure.Http;

namespace IdentityProvider.Server;

public sealed class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddClosedEndpoints();

        var app = builder.Build();
        app.MapHealthEndpoints();

        app.Run();
    }
}
