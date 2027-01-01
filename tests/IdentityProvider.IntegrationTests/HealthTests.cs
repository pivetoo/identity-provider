using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace IdentityProvider.IntegrationTests;

public class ServerHealthTests : HealthTests<Server.Program>;

public class ApiHealthTests : HealthTests<Api.Program>;

public abstract class HealthTests<TProgram> where TProgram : class
{
    private const string UnreachablePostgres =
        "Host=127.0.0.1;Port=1;Database=secret_database;Username=secret_user;Password=secret_password";

    [Theory]
    [InlineData("/health/live", HttpStatusCode.OK)]
    [InlineData("/health/ready", HttpStatusCode.ServiceUnavailable)]
    public async Task Reports_liveness_and_readiness_separately_when_postgres_is_down(
        string path, HttpStatusCode expected)
    {
        await using var factory = new WebProcessFactory<TProgram>(UnreachablePostgres);
        using var client = factory.CreateClient();

        var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Ready_returns_503_quickly_when_postgres_does_not_answer()
    {
        // Accepts connections at the TCP level and never replies.
        using var silentServer = new TcpListener(IPAddress.Loopback, 0);
        silentServer.Start();
        var port = ((IPEndPoint)silentServer.LocalEndpoint).Port;

        await using var factory = new WebProcessFactory<TProgram>($"Host=127.0.0.1;Port={port};Username=test;Password=test");
        using var client = factory.CreateClient();

        var elapsed = Stopwatch.StartNew();
        var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        // The check gives up after 3 seconds. Npgsql alone would wait 15.
        Assert.InRange(elapsed.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Simultaneous_readiness_requests_share_one_connection_attempt()
    {
        using var silentServer = new TcpListener(IPAddress.Loopback, 0);
        silentServer.Start();
        var port = ((IPEndPoint)silentServer.LocalEndpoint).Port;

        await using var factory = new WebProcessFactory<TProgram>($"Host=127.0.0.1;Port={port};Username=test;Password=test");
        using var client = factory.CreateClient();

        var responses = await Task.WhenAll(Enumerable.Range(0, 50)
            .Select(_ => client.GetAsync("/health/ready", TestContext.Current.CancellationToken)));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode));

        var connections = 0;
        while (silentServer.Pending())
        {
            using var connection = await silentServer.AcceptSocketAsync(TestContext.Current.CancellationToken);
            connections++;
        }

        Assert.Equal(1, connections);
    }

    [Theory]
    [InlineData("/health/live", "Healthy")]
    [InlineData("/health/ready", "Unhealthy")]
    public async Task Responses_only_contain_the_status(string path, string expected)
    {
        await using var factory = new WebProcessFactory<TProgram>(UnreachablePostgres);
        using var client = factory.CreateClient();

        var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(expected, body);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task Startup_fails_when_the_connection_string_is_missing(string? postgres)
    {
        await using var factory = new WebProcessFactory<TProgram>(postgres);

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("ConnectionStrings:Postgres", exception.ToString());
    }

    [Theory]
    [InlineData("Host=db;Username=test;Password=first_part;second_part=x")]
    [InlineData("Host=db;Port=second_part")]
    [InlineData("Username=test;Password=second_part")]
    public async Task Startup_fails_without_revealing_a_malformed_connection_string(string postgres)
    {
        await using var factory = new WebProcessFactory<TProgram>(postgres);

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("ConnectionStrings:Postgres", exception.ToString());
        Assert.DoesNotContain("second_part", exception.ToString());
    }
}
