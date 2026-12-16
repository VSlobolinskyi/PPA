using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace PpaSettlement.Testing;

/// <summary>
/// A fault on the database, injected where a context opens its connection: while armed, each opening throws the
/// exception <see cref="Arm"/> was given, before any connection is made, so it works on a host whose database cannot
/// be reached as well as on the container. Disarmed, it lets every opening through.
/// </summary>
public sealed class DatabaseFault : IDbConnectionInterceptor
{
    private readonly Lock _gate = new();
    private Func<Exception>? _make;
    private int _remaining;
    private int _injected;

    /// <summary>How many openings it has failed.</summary>
    public int Injected => Volatile.Read(ref _injected);

    /// <summary>Called after each injected failure, before it is thrown: a test's clock may move on here.</summary>
    public Action? OnInjected { get; set; }

    /// <summary>Fails the next <paramref name="count"/> openings (all of them by default) with <paramref name="make"/>'s exception.</summary>
    public void Arm(Func<Exception> make, int count = int.MaxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        lock (_gate)
        {
            _make = make;
            _remaining = count;
        }
    }

    /// <summary>Lets every opening through from now on.</summary>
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
        ThrowIfArmed();
        return result;
    }

    public ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        ThrowIfArmed();
        return ValueTask.FromResult(result);
    }

    private void ThrowIfArmed()
    {
        Func<Exception>? make;
        lock (_gate)
        {
            if (_make is null || _remaining == 0)
            {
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
