using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace IdentityProvider.Infrastructure.Persistence;

/// <summary>Used only by dotnet-ef to generate migrations. It never connects to a database.</summary>
internal sealed class ProviderDbContextFactory : IDesignTimeDbContextFactory<ProviderDbContext>
{
    public ProviderDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ProviderDbContext>().UseNpgsql();
        ProviderDbContext.ConfigureModel(options);
        return new ProviderDbContext(options.Options);
    }
}
