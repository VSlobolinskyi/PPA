using System.Collections.Frozen;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PpaSettlement.Data;
using PpaSettlement.Data.Resilience;

namespace PpaSettlement.Api.Tenancy;

/// <summary>
/// Every tenant, read from the <c>Tenant</c> rows and kept for the process's life once a read finds at least one, so
/// a lookup (a known key or an unknown one) reads no database after that. The seed job is the tenants' one writer
/// (rule R2) and writes them once, before any tenant has data; on a first deployment the app can start before it runs.
/// <list type="bullet">
/// <item><b>One load at a time.</b> The current load is the process's, not a request's: it runs with no request's
/// execution context (neither its database deadline nor its trace), under the execution strategy's own budget.</item>
/// <item><b>What a lookup sees.</b> A load that found at least one tenant is kept and answered without a lock. A load
/// that has finished, failed or finding none, is replaced by whichever request asks next; it is never served
/// again.</item>
/// <item><b>Waiting.</b> A request waits on the current load until its own deadline. At the deadline it fails as the
/// database not answering in time (503), unless the load has just succeeded, which it then uses. When the load fails
/// before the deadline, the request takes the next load, or starts it, if the failed load ran out of its own budget
/// before the request's deadline and that deadline still leaves room; the load a request starts ends no earlier than
/// its deadline, so a request starts at most one, and loads never outnumber requests.</item>
/// </list>
/// </summary>
public sealed class TenantDirectory(
    Func<CancellationToken, Task<IReadOnlyCollection<RouteTenant>>> read, RetryPolicy policy, TimeProvider time)
{
    private readonly Lock _gate = new();
    private Load? _current;
    private FrozenDictionary<string, RouteTenant>? _kept;
    private FrozenDictionary<string, RouteTenant>? _latest;

    /// <summary>The tenants read from the database through a context of their own scope.</summary>
    public static Func<CancellationToken, Task<IReadOnlyCollection<RouteTenant>>> FromDatabase(IServiceScopeFactory scopes) =>
        async cancellationToken =>
        {
            await using var scope = scopes.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<SettlementDbContext>();
            return await context.Tenants.AsNoTracking()
                .Select(t => new RouteTenant(t.Id, t.Key))
                .ToListAsync(cancellationToken);
        };

    /// <summary>
    /// The latest load's tenants, even when it found none; null before any load has succeeded. The store answers from
    /// it, so a request reads the tenants once, through <see cref="GetAsync"/>, however the resolver asks.
    /// </summary>
    public FrozenDictionary<string, RouteTenant>? Latest => Volatile.Read(ref _latest);

    /// <summary>
    /// The tenants by key, compared ordinally: a key matches only exactly, although the column's collation ignores
    /// case and trailing spaces. Waits for the current load, or starts one, within the request's database deadline
    /// (<see cref="DatabaseDeadline"/>) when it has one; <paramref name="cancellationToken"/> ends this caller's wait,
    /// never the load.
    /// </summary>
    public async Task<FrozenDictionary<string, RouteTenant>> GetAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _kept) is { } kept)
        {
            return kept;
        }

        var deadline = DatabaseDeadline.Current;
        while (true)
        {
            var load = Current();
            try
            {
                return await WaitAsync(load, deadline, cancellationToken);
            }
            catch (RetryLimitExceededException) when (load.Tenants.IsFaulted && MayStartAnother(load, deadline))
            {
                // The load ran out of its own budget while this request still has time: take or start the next.
            }
        }
    }

    /// <summary>The current load, or a new one if there is none or the current one finished without a tenant to keep.</summary>
    private Load Current()
    {
        lock (_gate)
        {
            if (_current is not { } load
                || load.Tenants.IsFaulted
                || load.Tenants.IsCanceled
                || load.Tenants.IsCompletedSuccessfully && load.Tenants.Result.Count == 0)
            {
                _current = load = Start();
            }
            return load;
        }
    }

    /// <summary>
    /// Starts a load with the calling request's execution context left behind, so the load carries neither the
    /// request's database deadline nor its trace, and its execution strategy sets its own budget.
    /// </summary>
    private Load Start()
    {
        var ends = time.GetUtcNow() + policy.Budget;
        using (ExecutionContext.SuppressFlow())
        {
            return new Load(Task.Run(LoadAsync), ends);
        }
    }

    private async Task<FrozenDictionary<string, RouteTenant>> LoadAsync()
    {
        var tenants = (await read(CancellationToken.None)).ToFrozenDictionary(t => t.Identifier, StringComparer.Ordinal);
        Volatile.Write(ref _latest, tenants);
        if (tenants.Count > 0)
        {
            Volatile.Write(ref _kept, tenants);
        }
        return tenants;
    }

    /// <summary>
    /// The load's tenants once it finishes; its failure if it fails first. At the deadline, a failure as the database
    /// not answering in time, whatever the load's state, unless the load has succeeded by then.
    /// </summary>
    private async Task<FrozenDictionary<string, RouteTenant>> WaitAsync(
        Load load, DateTimeOffset? deadline, CancellationToken cancellationToken)
    {
        if (deadline is null)
        {
            return await load.Tenants.WaitAsync(cancellationToken);
        }

        var left = deadline.Value - time.GetUtcNow();
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var reached = Task.Delay(left > TimeSpan.Zero ? left : TimeSpan.Zero, time, timer.Token);
        await Task.WhenAny(load.Tenants, reached);
        await timer.CancelAsync();

        if (load.Tenants.IsCompletedSuccessfully)
        {
            return load.Tenants.Result;
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (!reached.IsCompletedSuccessfully)
        {
            // The load failed before the deadline: its own failure.
            return await load.Tenants;
        }
        throw new RetryLimitExceededException(
            "The tenants' load did not finish within the time the request has for the database.");
    }

    private bool MayStartAnother(Load failed, DateTimeOffset? deadline) =>
        deadline is { } own
        && failed.Ends + policy.MinimumAttempt <= own
        && own - time.GetUtcNow() >= policy.MinimumAttempt;

    /// <summary>A load of the tenants, and when its execution strategy's budget ends.</summary>
    private sealed record Load(Task<FrozenDictionary<string, RouteTenant>> Tenants, DateTimeOffset Ends);
}
