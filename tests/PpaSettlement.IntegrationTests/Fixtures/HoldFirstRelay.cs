using System.Net;
using System.Net.Sockets;
using Microsoft.Data.SqlClient;

namespace PpaSettlement.IntegrationTests.Fixtures;

/// <summary>
/// A relay on the loopback in front of the test database: it accepts the first connection and never answers it, as a
/// database gateway holds a connect on a half-open path, and passes each later connection through to the database,
/// byte for byte both ways, so SqlClient's own handshake and login run end to end.
/// </summary>
public sealed class HoldFirstRelay : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly string _host;
    private readonly int _port;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Socket> _held = [];
    private readonly List<Task> _pipes = [];
    private readonly Lock _gate = new();
    private readonly Task _accepting;
    private int _connections;

    /// <param name="connectionString">The test database's connection string, whose server the relay passes to.</param>
    public HoldFirstRelay(string connectionString)
    {
        var source = new SqlConnectionStringBuilder(connectionString).DataSource;
        if (source.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
        {
            source = source[4..];
        }
        var comma = source.LastIndexOf(',');
        _host = comma < 0 ? source : source[..comma];
        _port = comma < 0 ? 1433 : int.Parse(source[(comma + 1)..], System.Globalization.CultureInfo.InvariantCulture);
        _listener.Start();
        _accepting = AcceptAsync();
    }

    /// <summary>How many connections it has accepted, the held one included.</summary>
    public int Connections => Volatile.Read(ref _connections);

    /// <summary><paramref name="connectionString"/> with its server replaced by this relay.</summary>
    public string Through(string connectionString) =>
        new SqlConnectionStringBuilder(connectionString)
        {
            DataSource = $"tcp:127.0.0.1,{((IPEndPoint)_listener.LocalEndpoint).Port}",
        }.ConnectionString;

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var socket = await _listener.AcceptSocketAsync(_stop.Token);
                var number = Interlocked.Increment(ref _connections);
                lock (_gate)
                {
                    if (number == 1)
                    {
                        _held.Add(socket);
                    }
                    else
                    {
                        _pipes.Add(PassAsync(socket));
                    }
                }
            }
        }
        catch (Exception) when (_stop.IsCancellationRequested)
        {
            // The relay stopped: an accept in progress ends as a cancellation or a socket error. A failure before the
            // stop is a fault of the loop, and disposal rethrows it.
        }
    }

    private async Task PassAsync(Socket client)
    {
        using var upstream = new TcpClient();
        await using var inbound = new NetworkStream(client, ownsSocket: true);
        try
        {
            await upstream.ConnectAsync(_host, _port, _stop.Token);
            await using var outbound = upstream.GetStream();
            await Task.WhenAny(
                inbound.CopyToAsync(outbound, _stop.Token),
                outbound.CopyToAsync(inbound, _stop.Token));
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException)
        {
            // Either side closed, or the relay stopped: the connection ends with it.
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _accepting;
        Task[] pipes;
        lock (_gate)
        {
            foreach (var socket in _held)
            {
                socket.Dispose();
            }
            pipes = [.. _pipes];
        }
        await Task.WhenAll(pipes);
        _stop.Dispose();
    }
}
