using System.Data;
using System.Data.Common;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace PpaSettlement.IntegrationTests.Commands;

/// <summary>
/// The session id of the last connection a host's contexts opened, read from the server (<c>@@SPID</c>), so a test can
/// watch that session from another connection.
/// </summary>
internal sealed class SessionOf : DbConnectionInterceptor
{
    private int _session;

    /// <summary>The session id, or none before the first connection opened.</summary>
    public int? Session
    {
        get
        {
            var session = Volatile.Read(ref _session);
            return session > 0 ? session : null;
        }
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CAST(@@SPID AS int)";
        Volatile.Write(ref _session, (int)(await command.ExecuteScalarAsync(cancellationToken))!);
    }
}

/// <summary>
/// Once, just after the host's command closes the reader of a query <paramref name="matches"/> picks, starts
/// <paramref name="other"/> in the background, and then holds the command there, polling from a connection of its own,
/// until <paramref name="other"/> has completed or its session (<paramref name="session"/>) is seen waiting on a lock
/// (<c>sys.dm_exec_requests.wait_type LIKE 'LCK%'</c>), or <paramref name="timeout"/> passes, which the test then
/// fails on. It never waits for <paramref name="other"/> to complete: a command the first one blocks would never do so.
/// </summary>
internal sealed class StartsAnotherCommandAfter(
    Func<DbCommand, bool> matches, Func<Task> other, SessionOf session, string connectionString, TimeSpan timeout)
    : DbCommandInterceptor
{
    private int _started;

    /// <summary>Started when <see cref="Other"/> starts: the time it took, and when it was seen waiting, are read on it.</summary>
    public Stopwatch Clock { get; } = new();

    /// <summary>The other command, once started.</summary>
    public Task? Other { get; private set; }

    /// <summary>When, on <see cref="Clock"/>, the other command's session was first seen waiting on a lock; none if never.</summary>
    public TimeSpan? SeenWaiting { get; private set; }

    /// <summary>Whether the poll ended at its timeout, neither completion nor a lock wait seen.</summary>
    public bool TimedOut { get; private set; }

    public override async ValueTask<InterceptionResult> DataReaderClosingAsync(
        DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
    {
        if (matches(command) && Interlocked.CompareExchange(ref _started, 1, 0) == 0)
        {
            Clock.Start();
            Other = Task.Run(other);
            await PollAsync();
        }
        return result;
    }

    private async Task PollAsync()
    {
        await using var watch = new SqlConnection(connectionString);
        await watch.OpenAsync(CancellationToken.None);
        while (!Other!.IsCompleted)
        {
            if (session.Session is { } id)
            {
                await using var query = watch.CreateCommand();
                query.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE session_id = @session AND wait_type LIKE 'LCK%'";
                query.Parameters.Add(new SqlParameter("@session", SqlDbType.Int) { Value = id });
                if ((int)(await query.ExecuteScalarAsync(CancellationToken.None))! > 0)
                {
                    SeenWaiting = Clock.Elapsed;
                    return;
                }
            }
            if (Clock.Elapsed > timeout)
            {
                TimedOut = true;
                return;
            }
            await Task.Delay(TimeSpan.FromMilliseconds(10), CancellationToken.None);
        }
    }
}

/// <summary>
/// The isolation level each transaction of a host's contexts runs at, as the server reports it
/// (<c>sys.dm_exec_sessions.transaction_isolation_level</c>, read inside the transaction before its first command).
/// </summary>
internal sealed class IsolationProbe : DbCommandInterceptor
{
    private readonly Lock _gate = new();
    private readonly List<short> _levels = [];
    private DbTransaction? _last;

    /// <summary>The levels read, one per transaction, in order: 2 is READ COMMITTED, 4 SERIALIZABLE.</summary>
    public IReadOnlyList<short> Levels
    {
        get
        {
            lock (_gate)
            {
                return [.. _levels];
            }
        }
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        if (command.Transaction is { } transaction && !ReferenceEquals(transaction, _last))
        {
            _last = transaction;
            await using var probe = command.Connection!.CreateCommand();
            probe.Transaction = transaction;
            probe.CommandText = "SELECT transaction_isolation_level FROM sys.dm_exec_sessions WHERE session_id = @@SPID";
            var level = (short)(await probe.ExecuteScalarAsync(cancellationToken))!;
            lock (_gate)
            {
                _levels.Add(level);
            }
        }
        return result;
    }
}
