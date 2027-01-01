using System.Diagnostics;

namespace IdentityProvider.IntegrationTests;

/// <summary>Runs the real process, because its exit code and output are what an operator sees.</summary>
public class WorkerTests
{
    private const int TestTimeout = 30_000;

    [Theory(Timeout = TestTimeout)]
    [InlineData(null)]
    [InlineData("Host=db;Username=test;Password=first_part;second_part=x")]
    public async Task Startup_fails_without_revealing_the_connection_string(string? postgres)
    {
        using var worker = StartWorker(postgres);
        var output = worker.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var errors = worker.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);

        try
        {
            await worker.WaitForExitAsync(TestContext.Current.CancellationToken);
        }
        finally
        {
            worker.Kill();
        }

        Assert.NotEqual(0, worker.ExitCode);
        Assert.Contains("ConnectionStrings:Postgres", await errors);
        Assert.DoesNotContain("second_part", await output + await errors);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task Keeps_running_when_postgres_is_down()
    {
        using var worker = StartWorker("Host=127.0.0.1;Port=1;Username=test;Password=test");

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

    private static Process StartWorker(string? postgres)
    {
        var start = new ProcessStartInfo("dotnet", [typeof(Worker.Program).Assembly.Location])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["ConnectionStrings__Postgres"] = postgres;

        return Process.Start(start)!;
    }
}
