using System.Net;
using System.Net.Sockets;
using System.Text;

namespace IdentityProvider.IntegrationTests;

/// <summary>Fails in ways that a real mail server cannot be told to.</summary>
internal sealed class BrokenMailServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly TaskCompletionSource _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly bool _answers;

    /// <param name="answers">
    /// False never says a word. True accepts the message, and then drops the connection instead of saying goodbye.
    /// </param>
    public BrokenMailServer(bool answers)
    {
        _answers = answers;
        _listener.Start();
        _ = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public int Accepted { get; private set; }

    /// <summary>Runs when a message was received, before the client is told.</summary>
    public Func<Task> OnReceived { get; init; } = () => Task.CompletedTask;

    /// <summary>Completes when a client connects.</summary>
    public Task Connected => _connected.Task;

    public void Dispose() => _listener.Dispose();

    private async Task AcceptAsync()
    {
        while (true)
        {
            var client = await _listener.AcceptTcpClientAsync();
            _connected.TrySetResult();

            if (_answers)
            {
                _ = TalkAsync(client);
            }
        }
    }

    private async Task TalkAsync(TcpClient client)
    {
        using var connection = client;
        using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
        await using var writer = new StreamWriter(client.GetStream(), Encoding.ASCII) { AutoFlush = true, NewLine = "\r\n" };
        await writer.WriteLineAsync("220 broken");

        while (await reader.ReadLineAsync() is { } command && command != "QUIT")
        {
            if (command != "DATA")
            {
                await writer.WriteLineAsync("250 ok");
                continue;
            }

            await writer.WriteLineAsync("354 go on");
            while (await reader.ReadLineAsync() is not (null or "."))
            {
            }

            Accepted++;
            await OnReceived();
            await writer.WriteLineAsync("250 accepted");
        }
    }
}
