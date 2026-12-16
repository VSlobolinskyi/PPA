using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace PpaSettlement.Testing;

/// <summary>
/// While armed, a connect that waits until its try is cancelled, then fails with an error of its own that is not a
/// cancellation: a real failure that comes just after a try's deadline. Disarmed, it lets every connect through.
/// </summary>
public sealed class FailsWhenCancelled : DbConnectionInterceptor
{
    private volatile bool _armed;
    private int _failed;

    /// <summary>The error's message.</summary>
    public const string Message = "A failure of its own, just after the deadline.";

    /// <summary>How many connects it has failed.</summary>
    public int Failed => Volatile.Read(ref _failed);

    public void Arm() => _armed = true;

    public override async ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        if (!_armed)
        {
            return result;
        }
        try
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Interlocked.Increment(ref _failed);
            throw new InvalidOperationException(Message);
        }
        return result;
    }
}
