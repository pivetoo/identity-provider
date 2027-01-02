using System.Collections.Concurrent;
using IdentityProvider.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace IdentityProvider.IntegrationTests;

/// <summary>The services of the real Worker, with a clock that only moves when the test says so.</summary>
internal sealed class TestWorker : ILoggerProvider, ILogger
{
    private readonly ConcurrentQueue<string> _logs = new();
    private readonly IHost _host;

    public TestWorker(Dictionary<string, string?> settings)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new() { EnvironmentName = Environments.Development });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddWorker(builder.Configuration, builder.Environment);
        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.Logging.AddProvider(this);
        _host = builder.Build();
    }

    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    /// <summary>Warnings and errors, in order.</summary>
    public string[] Logs => [.. _logs];

    public T Get<T>() where T : notnull => _host.Services.GetRequiredService<T>();

    /// <summary>Sends until nothing is due.</summary>
    public async Task SendAllAsync()
    {
        while (await Get<Worker.Emails.EmailDispatcher>().RunOnceAsync(TestContext.Current.CancellationToken))
        {
        }
    }

    public void Dispose() => _host?.Dispose();

    ILogger ILoggerProvider.CreateLogger(string categoryName) => this;

    IDisposable? ILogger.BeginScope<TState>(TState state) => null;

    bool ILogger.IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

    void ILogger.Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (logLevel >= LogLevel.Warning)
        {
            _logs.Enqueue($"{logLevel}: {formatter(state, exception)}");
        }
    }
}
