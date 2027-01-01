using System.Diagnostics;

namespace IdentityProvider.IntegrationTests;

/// <summary>Runs the real process, because its exit code and output are what an operator sees.</summary>
internal static class WorkerProcess
{
    public static Process Start(Dictionary<string, string?> settings, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet", [typeof(Worker.Program).Assembly.Location, .. arguments])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (var (name, value) in settings)
        {
            start.Environment[name.Replace(":", "__")] = value;
        }

        return Process.Start(start)!;
    }

    public static async Task<(int ExitCode, string Output)> RunAsync(
        Dictionary<string, string?> settings, params string[] arguments)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var worker = Start(settings, arguments);

        try
        {
            var output = worker.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = worker.StandardError.ReadToEndAsync(timeout.Token);
            await worker.WaitForExitAsync(timeout.Token);

            return (worker.ExitCode, await output + await errors);
        }
        finally
        {
            worker.Kill();
        }
    }
}
