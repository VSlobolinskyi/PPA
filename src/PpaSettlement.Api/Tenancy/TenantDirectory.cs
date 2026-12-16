using System.Collections.Frozen;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PpaSettlement.Data;
using PpaSettlement.Data.Resilience;

namespace PpaSettlement.Api.Tenancy;

/// <summary>
/// Every tenant, read from the <c>Tenant</c> rows once, at the first tenant request, and kept for the process's life,
/// so a lookup (a known key or an unknown one) reads no database after that. The seed job is the tenants' one writer
/// (rule R2) and writes them once, before any tenant has data.
/// <list type="bullet">
/// <item>A load that finds no tenant is not kept: on a first deployment the app can start before the seed job has
/// written the tenants, and the next request loads again.</item>
/// <item>A load that fails (the database still waking, say) is not kept either: its failure reaches the requests
/// waiting on it, and the next request loads again.</item>
/// <item>Concurrent requests share one load. The load is the process's, not a request's: it runs with no request's
/// context (neither its database deadline nor its trace) and under a budget of its own, the API's retry budget.
/// Each request waits for it only until its own deadline; a request that joined a load another request started, and
/// saw it fail, starts the next one if its own deadline leaves room.</item>
/// </list>
/// </summary>
public sealed class TenantDirectory(IServiceScopeFactory scopes, RetryPolicy policy, TimeProvider time)
{
    private readonly Lock _gate = new();
    private Task<FrozenDictionary<string, RouteTenant>>? _load;

    /// <summary>
    /// The tenants by key, compared ordinally: a key matches only exactly, although the column's collation ignores
    /// case and trailing spaces. Loads them first if no load has been kept; <paramref name="cancellationToken"/> ends
    /// this caller's wait, never the shared load.
    /// </summary>
    public async Task<FrozenDictionary<string, RouteTenant>> GetAsync(CancellationToken cancellationToken)
    {
        // Once a load has been kept, every lookup is answered here, without the lock.
        if (Volatile.Read(ref _load) is { IsCompletedSuccessfully: true } kept && kept.Result.Count > 0)
        {
            return kept.Result;
        }

        var startedOne = false;
        while (true)
        {
            Task<FrozenDictionary<string, RouteTenant>> load;
            lock (_gate)
            {
                if (_load is null)
                {
                    _load = Start();
                    startedOne = true;
                }
                load = _load;
            }

            try
            {
                var tenants = await WaitAsync(load, cancellationToken);
                if (tenants.Count == 0)
                {
                    Forget(load);
                }
                return tenants;
            }
            catch when (load.IsFaulted || load.IsCanceled)
            {
                Forget(load);
                // A request that only joined another's load may start its own, once, if its deadline leaves room.
                if (startedOne || !HasRoomForALoad())
                {
                    throw;
                }
            }
        }
    }

    /// <summary>
    /// Starts a load with the calling request's execution context left behind, so the load carries neither the
    /// request's database deadline nor its trace, whichever request happens to start it.
    /// </summary>
    private Task<FrozenDictionary<string, RouteTenant>> Start()
    {
        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(LoadAsync);
        }
    }

    private async Task<FrozenDictionary<string, RouteTenant>> LoadAsync()
    {
        using var budget = DatabaseDeadline.Begin(time.GetUtcNow() + policy.Budget);
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SettlementDbContext>();
        var tenants = await context.Tenants.AsNoTracking()
            .Select(t => new RouteTenant(t.Id, t.Key))
            .ToListAsync();
        return tenants.ToFrozenDictionary(t => t.Identifier, StringComparer.Ordinal);
    }

    /// <summary>
    /// Waits for <paramref name="load"/>, within the calling request's deadline when it has one. A wait that reaches
    /// the deadline first fails as the database not answering in time, the same failure as retries run out.
    /// </summary>
    private async Task<FrozenDictionary<string, RouteTenant>> WaitAsync(
        Task<FrozenDictionary<string, RouteTenant>> load, CancellationToken cancellationToken)
    {
        if (DatabaseDeadline.Current is not { } deadline)
        {
            return await load.WaitAsync(cancellationToken);
        }
        var left = deadline - time.GetUtcNow();
        try
        {
            return await load.WaitAsync(left > TimeSpan.Zero ? left : TimeSpan.Zero, time, cancellationToken);
        }
        catch (TimeoutException) when (!load.IsCompleted)
        {
            throw new RetryLimitExceededException(
                "The tenants' load did not finish within the time the request has for the database.");
        }
    }

    private bool HasRoomForALoad() =>
        DatabaseDeadline.Current is { } deadline && deadline - time.GetUtcNow() >= policy.MinimumAttempt;

    /// <summary>Drops <paramref name="load"/>, unless a later one has already replaced it, so the next lookup loads again.</summary>
    private void Forget(Task<FrozenDictionary<string, RouteTenant>> load)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_load, load))
            {
                _load = null;
            }
        }
    }
}
