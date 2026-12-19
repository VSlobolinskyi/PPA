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
/// <paramref name="other"/> in the background, and then holds the command there until <paramref name="other"/> has
/// completed, or <paramref name="timeout"/> passes, which the test then fails on: a command the held one blocks never
/// completes while it is held. Meanwhile it polls, from a connection of its own, whether the other's session
/// (<paramref name="session"/>) is waiting on a lock (<c>sys.dm_exec_requests.wait_type LIKE 'LCK%'</c>).
/// </summary>
internal sealed class StartsAnotherCommandAfter(
    Func<DbCommand, bool> matches, Func<Task> other, SessionOf session, string connectionString, TimeSpan timeout)
    : DbCommandInterceptor
{
    private readonly HoldsForAnother _hold = new(other, session, connectionString, timeout);

    /// <summary>Started when <see cref="Other"/> starts: the time it took, and when it was seen waiting, are read on it.</summary>
    public Stopwatch Clock => _hold.Clock;

    /// <summary>The other command, once started.</summary>
    public Task? Other => _hold.Other;

    /// <summary>When, on <see cref="Clock"/>, the other command's session was first seen waiting on a lock; none if never.</summary>
    public TimeSpan? SeenWaiting => _hold.SeenWaiting;

    /// <summary>Whether the hold ended at its timeout, the other command not completed.</summary>
    public bool TimedOut => _hold.TimedOut;

    public override async ValueTask<InterceptionResult> DataReaderClosingAsync(
        DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
    {
        if (matches(command))
        {
            await _hold.OnceAsync();
        }
        return result;
    }
}

/// <summary>
/// Once, just before the host's command commits its transaction (after every write it sends, before the commit that
/// releases their locks), starts <paramref name="other"/> in the background and holds the commit until
/// <paramref name="other"/> has completed, or <paramref name="timeout"/> passes, which the test then fails on.
/// Meanwhile it polls whether the other's session (<paramref name="session"/>) is waiting on a lock, as
/// <see cref="StartsAnotherCommandAfter"/> does. With <paramref name="first"/>, that runs on the held transaction
/// before the other command starts: what the held command has taken is read there, before anything else can change it.
/// </summary>
internal sealed class StartsAnotherCommandBeforeCommit(
    Func<Task> other, SessionOf session, string connectionString, TimeSpan timeout,
    Func<DbTransaction, Task>? first = null)
    : DbTransactionInterceptor
{
    private int _first;

    private readonly HoldsForAnother _hold = new(other, session, connectionString, timeout);

    /// <summary>The other command, once started.</summary>
    public Task? Other => _hold.Other;

    /// <summary>When, after the other command started, its session was first seen waiting on a lock; none if never.</summary>
    public TimeSpan? SeenWaiting => _hold.SeenWaiting;

    /// <summary>Whether the hold ended at its timeout, the other command not completed.</summary>
    public bool TimedOut => _hold.TimedOut;

    public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        if (first is not null && Interlocked.CompareExchange(ref _first, 1, 0) == 0)
        {
            await first(transaction);
        }
        await _hold.OnceAsync();
        return result;
    }
}

/// <summary>
/// The hold <see cref="StartsAnotherCommandAfter"/> and <see cref="StartsAnotherCommandBeforeCommit"/> share: once,
/// starts <paramref name="other"/> and waits for it to complete, or for <paramref name="timeout"/> to pass, polling from
/// a connection of its own whether the other's session (<paramref name="session"/>) is waiting on a lock
/// (<c>sys.dm_exec_requests.wait_type LIKE 'LCK%'</c>).
/// </summary>
internal sealed class HoldsForAnother(Func<Task> other, SessionOf session, string connectionString, TimeSpan timeout)
{
    private int _started;

    /// <summary>Started when <see cref="Other"/> starts.</summary>
    public Stopwatch Clock { get; } = new();

    /// <summary>The other command, once started.</summary>
    public Task? Other { get; private set; }

    /// <summary>When, on <see cref="Clock"/>, the other command's session was first seen waiting on a lock; none if never.</summary>
    public TimeSpan? SeenWaiting { get; private set; }

    /// <summary>Whether the hold ended at its timeout, the other command not completed.</summary>
    public bool TimedOut { get; private set; }

    /// <summary>The hold, the first time it is called; later calls return at once.</summary>
    public async Task OnceAsync()
    {
        if (Interlocked.CompareExchange(ref _started, 1, 0) == 0)
        {
            Clock.Start();
            Other = Task.Run(other);
            await PollAsync();
        }
    }

    private async Task PollAsync()
    {
        await using var watch = new SqlConnection(connectionString);
        await watch.OpenAsync(CancellationToken.None);
        while (!Other!.IsCompleted)
        {
            if (SeenWaiting is null && session.Session is { } id)
            {
                await using var query = watch.CreateCommand();
                query.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE session_id = @session AND wait_type LIKE 'LCK%'";
                query.Parameters.Add(new SqlParameter("@session", SqlDbType.Int) { Value = id });
                if ((int)(await query.ExecuteScalarAsync(CancellationToken.None))! > 0)
                {
                    SeenWaiting = Clock.Elapsed;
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
/// Completes <see cref="Passed"/> just after the host's command closes the reader of a query <paramref name="matches"/>
/// picks, the first time it does: the point another command waits for (<see cref="MeetsAnotherCommandAfter"/>).
/// </summary>
internal sealed class SignalsAfter(Func<DbCommand, bool> matches) : DbCommandInterceptor
{
    private readonly TaskCompletionSource _passed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes once the host's command has passed the query.</summary>
    public Task Passed => _passed.Task;

    public override ValueTask<InterceptionResult> DataReaderClosingAsync(
        DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
    {
        if (matches(command))
        {
            _passed.TrySetResult();
        }
        return ValueTask.FromResult(result);
    }
}

/// <summary>
/// Once, just after the host's command closes the reader of a query <paramref name="matches"/> picks, starts
/// <paramref name="other"/> in the background, and holds the command there until <paramref name="met"/> completes (the
/// other command has passed the same point, which a <see cref="SignalsAfter"/> on its host reports) or
/// <paramref name="timeout"/> passes, which the test then fails on. Then both go on at once: the held command does
/// not wait for the other to complete.
/// </summary>
internal sealed class MeetsAnotherCommandAfter(
    Func<DbCommand, bool> matches, Func<Task> other, Task met, TimeSpan timeout)
    : DbCommandInterceptor
{
    private int _started;

    /// <summary>The other command, once started.</summary>
    public Task? Other { get; private set; }

    /// <summary>Whether the hold ended at its timeout, the other command not at the meeting point.</summary>
    public bool TimedOut { get; private set; }

    public override async ValueTask<InterceptionResult> DataReaderClosingAsync(
        DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
    {
        if (matches(command) && Interlocked.CompareExchange(ref _started, 1, 0) == 0)
        {
            Other = Task.Run(other);
            try
            {
                await met.WaitAsync(timeout, CancellationToken.None);
            }
            catch (TimeoutException)
            {
                TimedOut = true;
            }
        }
        return result;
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

    /// <summary>The levels read, one per transaction, in order: 2 is READ COMMITTED, 5 SNAPSHOT.</summary>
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
