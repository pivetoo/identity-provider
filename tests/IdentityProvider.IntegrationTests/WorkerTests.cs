using IdentityProvider.Infrastructure.Keys;

namespace IdentityProvider.IntegrationTests;

public class WorkerTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("Host=db;Username=test;Password=first_part;second_part=x")]
    public async Task Startup_fails_without_revealing_the_connection_string(string? postgres)
    {
        var (exitCode, output) = await WorkerProcess.RunAsync(new() { ["ConnectionStrings:Postgres"] = postgres });

        Assert.NotEqual(0, exitCode);
        Assert.Contains("ConnectionStrings:Postgres", output);
        Assert.DoesNotContain("second_part", output);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("seed", "unexpected")]
    [InlineData("migrate", "unexpected")]
    [InlineData("mail", "test", "--tenant", "acme")]
    public async Task Unknown_command_fails_instead_of_starting_the_worker(params string[] arguments)
    {
        var (exitCode, output) = await WorkerProcess.RunAsync(
            new() { ["ConnectionStrings:Postgres"] = "Host=127.0.0.1;Port=1;Username=test;Password=test" }, arguments);

        Assert.NotEqual(0, exitCode);
        Assert.Contains("migrate", output);
    }

    [Fact(Timeout = 30_000)]
    public async Task Keeps_running_when_postgres_is_down()
    {
        using var worker = WorkerProcess.Start(new()
        {
            ["ConnectionStrings:Postgres"] = "Host=127.0.0.1;Port=1;Username=test;Password=test",
            ["DOTNET_ENVIRONMENT"] = "Development",
            ["MasterKey"] = SigningKeyProtector.SampleMasterKey,
            ["Mail:Host"] = "127.0.0.1",
            ["Mail:From"] = "no-reply@example.com"
        });

        try
        {
            string? line;
            do
            {
                line = await worker.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken);
            }
            while (line?.Contains("Application started") == false);

            Assert.NotNull(line);
            Assert.False(worker.WaitForExit(TimeSpan.FromSeconds(1)));
        }
        finally
        {
            worker.Kill();
        }
    }
}
