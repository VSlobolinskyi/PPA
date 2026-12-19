using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests.Commands;

/// <summary>
/// The first commit reaches the server, and then its answer is lost: the wake-up error is thrown in its place, so
/// the caller sees the commit fail although it took effect.
/// </summary>
internal sealed class LosesTheFirstCommitAnswer : DbTransactionInterceptor
{
    private int _lost;

    public int Lost => Volatile.Read(ref _lost);

    public override Task TransactionCommittedAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        if (Interlocked.CompareExchange(ref _lost, 1, 0) == 0)
        {
            throw WakeUpError.Create();
        }
        return Task.CompletedTask;
    }
}
