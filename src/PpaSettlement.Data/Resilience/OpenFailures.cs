using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace PpaSettlement.Data.Resilience;

/// <summary>
/// Which failures a connection's open raised, before the connection opened: EF Core reports each one to its
/// interceptors as the open fails (<see cref="IDbConnectionInterceptor.ConnectionFailed"/>), and <see cref="Marker"/>,
/// which every context built by <see cref="DatabaseResilienceExtensions"/> carries, remembers that exception. A failure
/// on an open connection, a command's, is never reported there, so it is never marked.
/// </summary>
public static class OpenFailures
{
    /// <summary>SqlClient's number for a timeout, a connect's or a command's.</summary>
    public const int TimeoutNumber = -2;

    private static readonly ConditionalWeakTable<Exception, object> Marked = new();
    private static readonly object Seen = new();

    /// <summary>The interceptor that marks each exception a connection's open raised.</summary>
    public static IInterceptor Marker { get; } = new OpenFailureMarker();

    /// <summary>
    /// Whether <paramref name="exception"/>, or an exception in its chain of inner exceptions, is SqlClient's timeout
    /// (<see cref="TimeoutNumber"/>) raised by a connection's open: a connect that the connect timeout ended before the
    /// connection opened, or the stored failure of one that the pool's blocking period handed on. Nothing ran on that
    /// connection.
    /// </summary>
    public static bool IsConnectTimeout(Exception exception)
    {
        for (Exception? e = exception; e is not null; e = e.InnerException)
        {
            if (e is SqlException { Number: TimeoutNumber } && Marked.TryGetValue(e, out _))
            {
                return true;
            }
        }
        return false;
    }

    private sealed class OpenFailureMarker : DbConnectionInterceptor
    {
        public override void ConnectionFailed(DbConnection connection, ConnectionErrorEventData eventData) =>
            Marked.AddOrUpdate(eventData.Exception, Seen);

        public override Task ConnectionFailedAsync(
            DbConnection connection, ConnectionErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            Marked.AddOrUpdate(eventData.Exception, Seen);
            return Task.CompletedTask;
        }
    }
}
