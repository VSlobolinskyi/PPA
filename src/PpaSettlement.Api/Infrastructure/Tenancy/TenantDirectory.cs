using System.Collections.Frozen;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.Data;
using PpaSettlement.Data.Resilience;

namespace PpaSettlement.Api.Infrastructure.Tenancy;

/// <summary>
/// Every tenant, read from the <c>Tenant</c> rows and kept for the process's life once a read finds at least one, so
/// a lookup (a known key or an unknown one) reads no database after that. The seed job is the tenants' one writer
/// (rule R2) and writes them once, before any tenant has data; on a first deployment the app can start before it runs.
/// <list type="bullet">
/// <item><b>One load at a time.</b> The current load is the process's, not a request's: it runs with no request's
/// execution context (neither its database deadline nor its trace), under a budget of its own that it hands to its
/// execution strategy.</item>
/// <item><b>What a lookup sees.</b> A load that found at least one tenant is kept and answered without a lock. A load
/// that has finished otherwise (failed, cancelled or finding none) is replaced by whichever request asks next; it is
/// never served again.</item>
/// <item><b>Waiting.</b> A request waits on the current load until its own deadline. At the deadline it fails as the
/// database not answering in time (503), unless the load has just succeeded, which it then uses. A load that fails or
/// is cancelled before the deadline fails the request the same way, or, if the load ran out of its own budget before
/// the request's deadline and that deadline still leaves room, the request takes the next load or starts it; the load
/// a request starts ends no earlier than its deadline, so a request starts at most one, and loads never outnumber
/// requests.</item>
/// <item><b>A failed load is logged</b>, once, with its exception's type and SQL error number, never its message,
/// whether or not a request was still waiting for it.</item>
/// </list>
/// </summary>
public sealed class TenantDirectory(
    Func<Task<IReadOnlyCollection<RouteTenant>>> read, RetryPolicy policy, TimeProvider time, ILogger<TenantDirectory> logger)
{
    private readonly Lock _gate = new();
    private Load? _current;
    private FrozenDictionary<string, RouteTenant>? _latest;

    /// <summary>The tenants read from the database through a context of their own scope.</summary>
    public static Func<Task<IReadOnlyCollection<RouteTenant>>> FromDatabase(IServiceScopeFactory scopes) =>
        async () =>
        {
            await using var scope = scopes.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<SettlementDbContext>();
            return await context.Tenants.AsNoTracking()
                .Select(t => new RouteTenant(t.Id, t.Key))
                .ToListAsync();
        };

    /// <summary>
    /// The latest load's tenants, even when it found none; null before any load has succeeded. With at least one
    /// tenant, they are the kept tenants. The store answers from it, so a request reads the tenants once, through
    /// <see cref="GetAsync"/>, however the resolver asks.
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
        if (Latest is { Count: > 0 } kept)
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
            catch (RetryLimitExceededException) when (load.Tenants.IsCompleted && MayStartAnother(load, deadline))
            {
                // The load ran out of its own budget while this request still has time: take or start the next.
            }
        }
    }

    /// <summary>The current load while it runs or has found tenants; otherwise a new one.</summary>
    private Load Current()
    {
        lock (_gate)
        {
            if (_current is not { } load || load.Tenants.IsCompleted && !load.FoundTenants)
            {
                _current = load = Start();
            }
            return load;
        }
    }

    /// <summary>
    /// Starts a load with the calling request's execution context left behind, so the load carries neither the
    /// request's database deadline nor its trace.
    /// </summary>
    private Load Start()
    {
        var load = new Load();
        using (ExecutionContext.SuppressFlow())
        {
            load.Tenants = Task.Run(() => LoadAsync(load));
        }
        load.Tenants.ContinueWith(
            static (failed, state) => ((TenantDirectory)state!).LogFailure(failed.Exception!),
            this, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        return load;
    }

    /// <summary>
    /// The load itself: it takes its deadline as it starts and hands it to its execution strategy, so
    /// <see cref="Load.Ends"/> is the budget it runs under, whatever the work before its first query (a cold start's
    /// model build) costs.
    /// </summary>
    private async Task<FrozenDictionary<string, RouteTenant>> LoadAsync(Load load)
    {
        load.Ends = time.GetUtcNow() + policy.Budget;
        using var budget = DatabaseDeadline.Begin(load.Ends);
        var tenants = (await read()).ToFrozenDictionary(t => t.Identifier, StringComparer.Ordinal);
        Volatile.Write(ref _latest, tenants);
        return tenants;
    }

    /// <summary>
    /// The load's tenants once it finishes. At the deadline, or when the load is cancelled, a failure as the database
    /// not answering in time, whatever the load's state, unless the load has succeeded by then; a load that fails
    /// before the deadline, its own failure.
    /// </summary>
    private async Task<FrozenDictionary<string, RouteTenant>> WaitAsync(
        Load load, DateTimeOffset? deadline, CancellationToken cancellationToken)
    {
        var left = deadline is { } own ? own - time.GetUtcNow() : Timeout.InfiniteTimeSpan;
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var reached = Task.Delay(left < TimeSpan.Zero && left != Timeout.InfiniteTimeSpan ? TimeSpan.Zero : left, time,
            timer.Token);
        await Task.WhenAny(load.Tenants, reached);
        await timer.CancelAsync();

        if (load.Tenants.IsCompletedSuccessfully)
        {
            return load.Tenants.Result;
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (load.Tenants.IsFaulted && !reached.IsCompletedSuccessfully)
        {
            // The load failed before the deadline: its own failure.
            return await load.Tenants;
        }
        throw new RetryLimitExceededException(load.Tenants.IsCanceled
            ? "The tenants' load was cancelled."
            : "The tenants' load did not finish within the time the request has for the database.");
    }

    private bool MayStartAnother(Load failed, DateTimeOffset? deadline) =>
        deadline is { } own
        && failed.Ends + policy.MinimumAttempt <= own
        && own - time.GetUtcNow() >= policy.MinimumAttempt;

    private void LogFailure(AggregateException failure)
    {
        var cause = failure.InnerException ?? failure;
        logger.LogWarning("The tenants' load failed ({Cause}, SQL error {SqlErrorNumber})",
            cause.GetType().Name, DatabaseUnavailable.InnermostSqlErrorNumber(cause));
    }

    /// <summary>A load of the tenants, and when the budget it runs under ends.</summary>
    private sealed class Load
    {
        private long _endsTicks = DateTimeOffset.MaxValue.UtcTicks;

        public Task<FrozenDictionary<string, RouteTenant>> Tenants { get; set; } = null!;

        /// <summary>When the load's budget ends; the latest possible time until the load has taken it.</summary>
        public DateTimeOffset Ends
        {
            get => new(Interlocked.Read(ref _endsTicks), TimeSpan.Zero);
            set => Interlocked.Exchange(ref _endsTicks, value.UtcTicks);
        }

        public bool FoundTenants => Tenants.IsCompletedSuccessfully && Tenants.Result.Count > 0;
    }
}
