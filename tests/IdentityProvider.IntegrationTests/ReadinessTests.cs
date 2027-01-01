using System.Net;
using Testcontainers.PostgreSql;

namespace IdentityProvider.IntegrationTests;

[Trait("Requires", "Docker")]
public sealed class ReadinessTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();

    public async ValueTask InitializeAsync() => await _postgres.StartAsync();

    public async ValueTask DisposeAsync() => await _postgres.DisposeAsync();

    [Fact]
    public Task Server_is_ready_when_postgres_is_up() => AssertReadyAsync<Server.Program>();

    [Fact]
    public Task Api_is_ready_when_postgres_is_up() => AssertReadyAsync<Api.Program>();

    private async Task AssertReadyAsync<TProgram>() where TProgram : class
    {
        await using var factory = new WebProcessFactory<TProgram>(_postgres.GetConnectionString());
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
