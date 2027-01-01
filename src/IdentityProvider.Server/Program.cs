using IdentityProvider.Infrastructure;
using IdentityProvider.Infrastructure.Health;
using IdentityProvider.Infrastructure.Http;
using IdentityProvider.Infrastructure.Keys;
using IdentityProvider.Server.Discovery;

namespace IdentityProvider.Server;

public sealed class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddClosedEndpoints();
        builder.Services.AddSigningKeyProtector(builder.Configuration, builder.Environment);
        builder.Services.AddSingleton(PublicUrl.FromConfiguration(builder.Configuration));

        var app = builder.Build();
        app.MapHealthEndpoints();
        app.MapDiscoveryEndpoints();

        app.Run();
    }
}
