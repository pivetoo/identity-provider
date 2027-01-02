using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace IdentityProvider.IntegrationTests;

/// <summary>A real mail server that keeps what it receives. It can be stopped and started again at the same address.</summary>
public sealed class MailServer : IAsyncLifetime
{
    private readonly HttpClient _http;
    private readonly IContainer _mailpit;

    public MailServer()
    {
        Port = FreePort();
        var http = FreePort();
        _http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{http}") };
        _mailpit = new ContainerBuilder("axllent/mailpit:v1.35.2")
            .WithPortBinding(Port, 1025)
            .WithPortBinding(http, 8025)
            .WithWaitStrategy(Wait.ForUnixContainer()
                .UntilHttpRequestIsSucceeded(request => request.ForPort(8025).ForPath("/readyz")))
            .Build();
    }

    public int Port { get; }

    public async ValueTask InitializeAsync() => await StartAsync();

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _mailpit.DisposeAsync();
    }

    public Task StartAsync() => _mailpit.StartAsync(TestContext.Current.CancellationToken);

    public Task StopAsync() => _mailpit.StopAsync(TestContext.Current.CancellationToken);

    /// <summary>Every message that arrived for the address, as sender, subject and text.</summary>
    public async Task<string[]> ReceivedByAsync(string recipient)
    {
        var found = await _http.GetFromJsonAsync<JsonElement>(
            $"/api/v1/search?limit=100&query={Uri.EscapeDataString($"to:\"{recipient}\"")}",
            TestContext.Current.CancellationToken);

        return await Task.WhenAll(found.GetProperty("messages").EnumerateArray().Select(async item =>
        {
            var message = await _http.GetFromJsonAsync<JsonElement>(
                $"/api/v1/message/{item.GetProperty("ID").GetString()}", TestContext.Current.CancellationToken);
            var from = message.GetProperty("From");

            return $"{from.GetProperty("Name")} <{from.GetProperty("Address")}>"
                + $"|{message.GetProperty("Subject")}|{message.GetProperty("Text").GetString()!.Trim()}";
        }));
    }

    /// <summary>
    /// The ports are chosen here because Docker would choose new ones on every start. They are below the ones that the
    /// operating system hands out, which another connection could take before the container starts.
    /// </summary>
    private static int FreePort()
    {
        while (true)
        {
            var port = Random.Shared.Next(20_000, 30_000);
            using var listener = new TcpListener(IPAddress.Any, port);

            try
            {
                listener.Start();
                return port;
            }
            catch (SocketException)
            {
                // In use, so try another one.
            }
        }
    }
}
