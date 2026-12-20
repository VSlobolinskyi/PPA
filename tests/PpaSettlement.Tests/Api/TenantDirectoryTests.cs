using System.Collections.Frozen;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using PpaSettlement.Api.Infrastructure.Tenancy;
using PpaSettlement.Data.Resilience;
using PpaSettlement.Testing;

namespace PpaSettlement.Tests.Api;

/// <summary>
/// The tenants' shared load, with each load a task the test finishes: a request joins the current load as soon as its
/// call returns, so the order of events is the test's, not the machine's.
/// </summary>
[Trait("Kind", "unit")]
public sealed class TenantDirectoryTests
{
    private static readonly RouteTenant[] Two =
    [
        new(new Guid("00000001-0001-0000-0000-000000000001"), "tenant-a"),
        new(new Guid("00000002-0001-0000-0000-000000000001"), "tenant-b"),
    ];

    /// <summary>
    /// Request A starts the load at 0 s, with a deadline at 15 s; B joins it at 19.5 s, with a deadline at 39.5 s.
    /// The load gives up on its own budget: A fails as the database not answering; B, with time of its own, starts the
    /// next load and gets the tenants. Two requests, two loads. The load runs under its own deadline, 20 s from its
    /// start, which its read sees, not A's, and without A's trace.
    /// </summary>
    [Fact]
    public async Task LateJoinerGetsItsOwnBudget()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var reads = new Reads();
        var directory = new TenantDirectory(reads.Read, RetryPolicy.Api, clock, NullLogger<TenantDirectory>.Instance);
        var start = clock.GetUtcNow();

        using var trace = new Activity("request A").Start();
        var a = InRequest(directory, start + TimeSpan.FromSeconds(15));
        trace.Stop();
        var first = await reads.NextAsync();
        Assert.Equal(start + RetryPolicy.Api.Budget, first.Deadline);
        Assert.Null(first.Activity);

        clock.Advance(TimeSpan.FromSeconds(19.5));
        var b = InRequest(directory, clock.GetUtcNow() + TimeSpan.FromSeconds(20));
        Assert.Equal(1, reads.Count);

        first.Gate.SetException(new RetryLimitExceededException("The load ran out of its budget (test)."));
        await Assert.ThrowsAsync<RetryLimitExceededException>(() => a);

        var second = await reads.NextAsync();
        second.Gate.SetResult(Two);
        var tenants = await b;
        Assert.Equal(["tenant-a", "tenant-b"], tenants.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(2, reads.Count);
    }

    /// <summary>
    /// A load that finished finding no tenant, which no request waited on to the end (its request's deadline came
    /// first), is not served to the next request: that request starts a new load and gets the tenants written since.
    /// </summary>
    [Fact]
    public async Task EmptyLoadNobodyWaitedOnIsNotServed()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var reads = new Reads(inlineCompletion: true);
        var directory = new TenantDirectory(reads.Read, RetryPolicy.Api, clock, NullLogger<TenantDirectory>.Instance);

        var gaveUp = InRequest(directory, clock.GetUtcNow() + TimeSpan.FromMilliseconds(100));
        var first = await reads.NextAsync();
        await Assert.ThrowsAsync<RetryLimitExceededException>(() => gaveUp);

        // Finished here, inline: the load is done, and found no tenant, when SetResult returns.
        first.Gate.SetResult([]);
        Assert.Empty(directory.Latest!);

        var next = InRequest(directory, clock.GetUtcNow() + TimeSpan.FromSeconds(20));
        var second = await reads.NextAsync();
        second.Gate.SetResult(Two);
        Assert.Equal(2, (await next).Count);
        Assert.Equal(2, reads.Count);
    }

    /// <summary>
    /// A request whose deadline comes as the load finishes gets the tenants or the 503's failure, never anything else:
    /// tried many times, each with a load that finishes at once and a deadline already reached.
    /// </summary>
    [Fact]
    public async Task DeadlineMeetingAFinishedLoadIsTenantsOrUnavailable()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var outcomes = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < 300; i++)
        {
            var directory = new TenantDirectory(
                () => Task.FromResult<IReadOnlyCollection<RouteTenant>>(Two), RetryPolicy.Api, clock,
                NullLogger<TenantDirectory>.Instance);
            string outcome;
            try
            {
                var tenants = await InRequest(directory, clock.GetUtcNow());
                outcome = tenants.Count == 2 ? "tenants" : $"{tenants.Count} tenants";
            }
            catch (RetryLimitExceededException)
            {
                outcome = "unavailable";
            }
            catch (Exception e)
            {
                outcome = e.GetType().Name;
            }
            outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
        }
        Assert.True(outcomes.Keys.All(o => o is "tenants" or "unavailable"),
            "outcomes: " + string.Join(", ", outcomes.Select(o => $"{o.Key} {o.Value}")));
    }

    /// <summary>
    /// A load that ends cancelled fails its waiting request as the database not answering (the 503), never with the
    /// cancellation (a 500), and the next request starts a new load.
    /// </summary>
    [Fact]
    public async Task CancelledLoadIsUnavailable()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var reads = new Reads();
        var directory = new TenantDirectory(reads.Read, RetryPolicy.Api, clock, NullLogger<TenantDirectory>.Instance);

        var waiting = InRequest(directory, clock.GetUtcNow() + TimeSpan.FromSeconds(20));
        (await reads.NextAsync()).Gate.SetCanceled(TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<RetryLimitExceededException>(() => waiting);

        var next = InRequest(directory, clock.GetUtcNow() + TimeSpan.FromSeconds(20));
        (await reads.NextAsync()).Gate.SetResult(Two);
        Assert.Equal(2, (await next).Count);
        Assert.Equal(2, reads.Count);
    }

    /// <summary>Once a load has found tenants, a lookup answers from them and starts no load.</summary>
    [Fact]
    public async Task KeptTenantsAreServedWithoutAnotherLoad()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var reads = new Reads();
        var directory = new TenantDirectory(reads.Read, RetryPolicy.Api, clock, NullLogger<TenantDirectory>.Instance);

        var first = InRequest(directory, clock.GetUtcNow() + TimeSpan.FromSeconds(20));
        (await reads.NextAsync()).Gate.SetResult(Two);
        await first;

        Assert.Equal(2, (await InRequest(directory, clock.GetUtcNow() + TimeSpan.FromSeconds(20))).Count);
        Assert.Equal(2, (await directory.GetAsync(TestContext.Current.CancellationToken)).Count);
        Assert.Equal(1, reads.Count);
    }

    /// <summary>A call made as a request with <paramref name="deadline"/> makes it; it has joined a load when this returns.</summary>
    private static Task<FrozenDictionary<string, RouteTenant>> InRequest(TenantDirectory directory, DateTimeOffset deadline)
    {
        using (DatabaseDeadline.Begin(deadline))
        {
            return directory.GetAsync(TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Each read the directory makes: a task the test finishes, and what the read saw of its caller.</summary>
    private sealed class Reads(bool inlineCompletion = false)
    {
        private readonly Lock _gate = new();
        private readonly List<Read> _reads = [];
        private readonly SemaphoreSlim _started = new(0);
        private int _taken;

        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _reads.Count;
                }
            }
        }

        public Task<IReadOnlyCollection<RouteTenant>> Read()
        {
            var gate = new TaskCompletionSource<IReadOnlyCollection<RouteTenant>>(
                inlineCompletion ? TaskCreationOptions.None : TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                _reads.Add(new Read(gate, DatabaseDeadline.Current, Activity.Current));
            }
            _started.Release();
            return gate.Task;
        }

        /// <summary>The next read the directory started, once it has.</summary>
        public async Task<Read> NextAsync()
        {
            Assert.True(await _started.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken),
                "the directory started no read");
            lock (_gate)
            {
                return _reads[_taken++];
            }
        }
    }

    private sealed record Read(
        TaskCompletionSource<IReadOnlyCollection<RouteTenant>> Gate, DateTimeOffset? Deadline, Activity? Activity);
}
