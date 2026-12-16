using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace PpaSettlement.Testing;

/// <summary>Where <see cref="DatabaseFault"/> fails: as a context opens its connection, or as it sends a command.</summary>
public enum FaultPoint
{
    Open,
    Command,
}

/// <summary>
/// A fault on the database, injected before the database is reached: while armed, each connection opening (or each
/// command, by <see cref="FaultPoint"/>) after the first <c>skip</c> throws the exception <see cref="Arm"/> was given,
/// so it works on a host whose database cannot be reached as well as on the container. Disarmed, it lets everything
/// through.
/// </summary>
public sealed class DatabaseFault : IDbConnectionInterceptor, IDbCommandInterceptor
{
    private readonly Lock _gate = new();
    private Func<Exception>? _make;
    private FaultPoint _point;
    private int _skip;
    private int _remaining;
    private int _injected;

    /// <summary>How many openings or commands it has failed.</summary>
    public int Injected => Volatile.Read(ref _injected);

    /// <summary>Called after each injected failure, before it is thrown: a test's clock may move on here.</summary>
    public Action? OnInjected { get; set; }

    /// <summary>
    /// Fails the next <paramref name="count"/> openings or commands (all of them by default) at
    /// <paramref name="point"/> with <paramref name="make"/>'s exception, after letting <paramref name="skip"/> through.
    /// </summary>
    public void Arm(Func<Exception> make, int count = int.MaxValue, FaultPoint point = FaultPoint.Open, int skip = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        lock (_gate)
        {
            _make = make;
            _remaining = count;
            _point = point;
            _skip = skip;
        }
    }

    /// <summary>Lets everything through from now on.</summary>
    public void Disarm()
    {
        lock (_gate)
        {
            _make = null;
            _remaining = 0;
        }
    }

    public InterceptionResult ConnectionOpening(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        ThrowIfArmed(FaultPoint.Open);
        return result;
    }

    public ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        ThrowIfArmed(FaultPoint.Open);
        return ValueTask.FromResult(result);
    }

    public InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        ThrowIfArmed(FaultPoint.Command);
        return result;
    }

    public ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        ThrowIfArmed(FaultPoint.Command);
        return ValueTask.FromResult(result);
    }

    public InterceptionResult<int> NonQueryExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        ThrowIfArmed(FaultPoint.Command);
        return result;
    }

    public ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ThrowIfArmed(FaultPoint.Command);
        return ValueTask.FromResult(result);
    }

    public InterceptionResult<object> ScalarExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        ThrowIfArmed(FaultPoint.Command);
        return result;
    }

    public ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        ThrowIfArmed(FaultPoint.Command);
        return ValueTask.FromResult(result);
    }

    private void ThrowIfArmed(FaultPoint point)
    {
        Func<Exception>? make;
        lock (_gate)
        {
            if (_make is null || _remaining == 0 || _point != point)
            {
                return;
            }
            if (_skip > 0)
            {
                _skip--;
                return;
            }
            make = _make;
            if (_remaining != int.MaxValue)
            {
                _remaining--;
            }
        }
        Interlocked.Increment(ref _injected);
        OnInjected?.Invoke();
        throw make();
    }
}
