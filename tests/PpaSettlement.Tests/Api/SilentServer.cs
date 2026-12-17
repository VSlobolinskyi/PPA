using System.Net;
using System.Net.Sockets;

namespace PpaSettlement.Tests.Api;

/// <summary>
/// A server on the loopback that accepts each connection and never answers, as a database gateway holds a connect
/// while the database resumes: SqlClient's real <c>OpenAsync</c> waits on it until its own connect timeout or its
/// token ends the wait. Each instance listens on a port of its own, so its connection string, and SqlClient's
/// connection pool for it, are its own.
/// </summary>
public sealed class SilentServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly List<Socket> _accepted = [];
    private readonly Lock _gate = new();
    private readonly Task _accepting;
    private int _connections;
    private bool _stopped;

    public SilentServer()
    {
        _listener.Start();
        _accepting = AcceptAsync();
    }

    /// <summary>How many connections it has accepted.</summary>
    public int Connections => Volatile.Read(ref _connections);

    /// <summary>
    /// A connection string to this server with <paramref name="connectTimeoutSeconds"/> as its own connect timeout,
    /// the setting an operator may write.
    /// </summary>
    public string ConnectionString(int connectTimeoutSeconds) =>
        $"Server=tcp:127.0.0.1,{((IPEndPoint)_listener.LocalEndpoint).Port};Database=PpaSettlement;" +
        $"Encrypt=False;Connect Timeout={connectTimeoutSeconds}";

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var socket = await _listener.AcceptSocketAsync();
                Interlocked.Increment(ref _connections);
                lock (_gate)
                {
                    _accepted.Add(socket);
                }
            }
        }
        catch (Exception) when (Volatile.Read(ref _stopped))
        {
            // The listener stopped. It reports that in more than one shape: an accept in progress ends with a
            // SocketException or an ObjectDisposedException, and an accept begun after the stop throws
            // InvalidOperationException. A failure before the stop is a fault of the loop, and disposal rethrows it.
        }
    }

    public async ValueTask DisposeAsync()
    {
        Volatile.Write(ref _stopped, true);
        _listener.Stop();
        await _accepting;
        lock (_gate)
        {
            foreach (var socket in _accepted)
            {
                socket.Dispose();
            }
        }
    }
}
