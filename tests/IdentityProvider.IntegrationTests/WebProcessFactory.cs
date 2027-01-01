using IdentityProvider.Infrastructure.Keys;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace IdentityProvider.IntegrationTests;

public sealed class WebProcessFactory<TProgram>(
    string? postgres, string environment = "Development", Dictionary<string, string?>? settings = null)
    : WebApplicationFactory<TProgram>
    where TProgram : class
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("ConnectionStrings:Postgres", postgres);
        builder.UseSetting("MasterKey", SigningKeyProtector.SampleMasterKey);

        foreach (var (name, value) in settings ?? [])
        {
            builder.UseSetting(name, value);
        }
    }
}
