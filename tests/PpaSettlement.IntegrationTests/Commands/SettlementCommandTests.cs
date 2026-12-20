using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core.Time;
using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Entities;
using PpaSettlement.Data.Resilience;
using PpaSettlement.IntegrationTests.Fixtures;
using static PpaSettlement.IntegrationTests.Commands.MonthOfReadings;

namespace PpaSettlement.IntegrationTests.Commands;

/// <summary>
/// The settlement command on a seeded database (SPEC.md section 2, <c>SettlementRun</c>, <c>SettlementInterval</c>,
/// <c>Allocation</c> and the Settlement row; rules H2, H3, E3, E6): a month written through the reading command
/// settled into one run, a month missing a reading or with ratios the rules refuse writing nothing, the readings in
/// force settled, and a retry after a commit whose answer was lost writing one run.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class SettlementCommandTests(SqlServerFixture sql)
{
    /// <summary>A half-hour in the middle of the month, the one the tests leave out or correct.</summary>
    private static readonly DateTime Gap = new(2026, 11, 10, 3, 0, 0, DateTimeKind.Utc);

    /// <summary>Three retries, 50 ms apart, well inside a 30-second budget.</summary>
    private static readonly RetryPolicy Quick = new(
        Budget: TimeSpan.FromSeconds(30),
        ConnectCap: TimeSpan.FromSeconds(8),
        Delays: [TimeSpan.FromMilliseconds(50)],
        MaxRetryCount: 3,
        MinimumAttempt: TimeSpan.FromMilliseconds(100));

    /// <summary>How long a run is held for another command to complete or to be seen waiting on a lock.</summary>
    private static readonly TimeSpan PollTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Rule H3: tenant A's month written through the reading command, but for site S02's reading of one half-hour,
    /// fails <c>MissingReadings</c> naming that site and half-hour, and only it, and every table reads as before.
    /// </summary>
    [Fact]
    public async Task RunWithMissingReadingWritesNothing()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "settle_missing", cancel);
        await using var host = new CommandHost(database);
        var a = Seeded.Tenant("tenant-a");
        var sites = await SitesAsync(database, a.Id, cancel);
        await WriteMonthAsync(host, a, sites, 1_000, [400, 700, 200], cancel,
            leaveOut: v => v.Source == ReadingSource.Site && v.SourceId == sites["S02"] && v.IntervalStartUtc == Gap);
        var before = await database.TableStatesAsync(cancel);

        var result = await host.SendAsync(new SettlementCommand(a.Id, a.Customer, November.FirstDay), cancel);

        Assert.Equal((CommandErrorCode?)CommandErrorCode.MissingReadings, result.Error?.Code);
        Assert.Contains("site S02 at 2026-11-10T03:00:00Z", result.Error!.Message, StringComparison.Ordinal);
        Assert.Equal(1, Count(result.Error.Message, " at 20"));
        Assert.DoesNotContain("more", result.Error.Message, StringComparison.Ordinal);
        Assert.Equal(before, await database.TableStatesAsync(cancel));
    }

    /// <summary>
    /// Rule H3 on an empty month: tenant A's November with no reading at all misses its plant and three sites in each
    /// of 1,440 half-hours, 5,760 readings. The message names the first 10, the first half-hour's plant first, and
    /// then "and 5,750 more"; nothing is written.
    /// </summary>
    [Fact]
    public async Task RunWithNoReadingsWritesNothing()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "settle_empty", cancel);
        await using var host = new CommandHost(database);
        var a = Seeded.Tenant("tenant-a");
        var before = await database.TableStatesAsync(cancel);

        var result = await host.SendAsync(new SettlementCommand(a.Id, a.Customer, November.FirstDay), cancel);

        Assert.Equal((CommandErrorCode?)CommandErrorCode.MissingReadings, result.Error?.Code);
        var message = result.Error!.Message;
        Assert.Equal(10, Count(message, " at 20"));
        Assert.Contains("plant P01 at 2026-10-31T15:00:00Z, site S01 at 2026-10-31T15:00:00Z", message, StringComparison.Ordinal);
        Assert.EndsWith("and 5,750 more.", message, StringComparison.Ordinal);
        Assert.Equal(before, await database.TableStatesAsync(cancel));
    }

    /// <summary>
    /// SPEC.md sections 9.1 and 9.2, in every half-hour of November 2026, checked on the stored rows against the
    /// numbers computed by hand there. Tenant A (proportional, largest remainder): plant 1,000 Wh, sites S01, S02, S03
    /// 400, 700, 200, so each half-hour allocates 308, 538, 154 with top-ups 92, 162, 46 and no surplus. Tenant B
    /// (ratios 0.50, 0.30, 0.20, remainder to S01): plant 1,001 Wh, sites 600, 250, 400, so each half-hour allocates
    /// 501, 250, 200 with top-ups 99, 0, 200 and a surplus of 50. Each run has 1,440 intervals and 4,320 allocations,
    /// its generation is 1,440 times the plant's, and its stored surplus is the sum of its stored intervals' (rule E6).
    /// </summary>
    [Fact]
    public async Task RunRepeatsTheWorkedExamples()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "settle_examples", cancel);
        await using var host = new CommandHost(database);
        var a = Seeded.Tenant("tenant-a");
        var b = Seeded.Tenant("tenant-b");
        var sitesA = await SitesAsync(database, a.Id, cancel);
        var sitesB = await SitesAsync(database, b.Id, cancel);
        await WriteMonthAsync(host, a, sitesA, 1_000, [400, 700, 200], cancel);
        await WriteMonthAsync(host, b, sitesB, 1_001, [600, 250, 400], cancel);

        var runA = await host.SendAsync(new SettlementCommand(a.Id, a.Customer, November.FirstDay), cancel);
        var runB = await host.SendAsync(new SettlementCommand(b.Id, b.Customer, November.FirstDay), cancel);
        Assert.True(runA.Succeeded, runA.ToString());
        Assert.True(runB.Succeeded, runB.ToString());

        await AssertRunAsync(database, a, sitesA, runA.Value, generationWh: 1_440_000, surplusWh: 0, intervalSurplusWh: 0,
            new() { ["S01"] = (400, 308, 92), ["S02"] = (700, 538, 162), ["S03"] = (200, 154, 46) }, cancel);
        await AssertRunAsync(database, b, sitesB, runB.Value, generationWh: 1_441_440, surplusWh: 72_000, intervalSurplusWh: 50,
            new() { ["S01"] = (600, 501, 99), ["S02"] = (250, 250, 0), ["S03"] = (400, 200, 200) }, cancel);
    }

    /// <summary>
    /// The readings in force: tenant A's month on section 9.1's values, then the plant's value of one half-hour
    /// corrected to 2,000 Wh (version 2). That half-hour is settled at 2,000 Wh: each site gets all it used (400, 700,
    /// 200, no top-up) and 700 Wh is surplus; every other half-hour keeps 308, 538, 154. The run's generation is
    /// 1,439 × 1,000 + 2,000 = 1,441,000 and its surplus 700.
    /// </summary>
    [Fact]
    public async Task RunUsesTheReadingsInForce()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "settle_in_force", cancel);
        await using var host = new CommandHost(database);
        var a = Seeded.Tenant("tenant-a");
        var sites = await SitesAsync(database, a.Id, cancel);
        await WriteMonthAsync(host, a, sites, 1_000, [400, 700, 200], cancel);
        var corrected = await host.SendAsync(new ReadingCommand(a.Id, [new(ReadingSource.Plant, a.Plant, Gap, 2_000)]), cancel);
        Assert.True(corrected.Succeeded, corrected.ToString());

        var run = await host.SendAsync(new SettlementCommand(a.Id, a.Customer, November.FirstDay), cancel);

        Assert.True(run.Succeeded, run.ToString());
        await using var read = database.NewContext(a.Id);
        var stored = await read.SettlementRuns.SingleAsync(r => r.Id == run.Value, cancel);
        Assert.Equal((1_441_000L, 700L), (stored.GenerationWh, stored.SurplusWh));
        var interval = await read.SettlementIntervals.SingleAsync(i => i.SettlementRunId == run.Value && i.IntervalStartUtc == Gap, cancel);
        Assert.Equal((2_000L, 700L), (interval.GenerationWh, interval.SurplusWh));
        var code = sites.ToDictionary(s => s.Value, s => s.Key);
        var atGap = await read.Allocations.Where(x => x.SettlementRunId == run.Value && x.IntervalStartUtc == Gap).ToListAsync(cancel);
        Assert.Equal(
            [("S01", 400L, 400L, 0L), ("S02", 700L, 700L, 0L), ("S03", 200L, 200L, 0L)],
            atGap.Select(x => (code[x.SiteId], x.ConsumptionWh, x.PpaWh, x.TopUpWh)).OrderBy(x => x.Item1, StringComparer.Ordinal));
        var next = Gap + HalfHour.Length;
        var afterGap = await read.Allocations.Where(x => x.SettlementRunId == run.Value && x.IntervalStartUtc == next).ToListAsync(cancel);
        Assert.Equal(
            [("S01", 308L), ("S02", 538L), ("S03", 154L)],
            afterGap.Select(x => (code[x.SiteId], x.PpaWh)).OrderBy(x => x.Item1, StringComparer.Ordinal));
    }

    /// <summary>
    /// Rule E3: tenant B's month, with its ratios arranged in this test's own database as a scenario would, fails
    /// <c>InvalidRatios</c> naming the month and the sites, and writes nothing. First with one half-hour's plant
    /// reading missing and S02's ratio at 0.20, so the sum is 0.90: the answer is still <c>InvalidRatios</c>, naming no
    /// missing half-hour, since the ratios are checked before any reading (E3 before H3). Then with the month complete
    /// and the same ratios; then with S02 back at 0.30 and S03's ratio removed. With S03's ratio back the month
    /// settles, so only the ratios refused it.
    /// </summary>
    [Fact]
    public async Task InvalidRatiosWritesNothing()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "settle_ratios", cancel);
        await using var host = new CommandHost(database);
        var b = Seeded.Tenant("tenant-b");
        var sites = await SitesAsync(database, b.Id, cancel);
        await WriteMonthAsync(host, b, sites, 1_001, [600, 250, 400], cancel,
            leaveOut: v => v.Source == ReadingSource.Plant && v.IntervalStartUtc == Gap);
        var command = new SettlementCommand(b.Id, b.Customer, November.FirstDay);

        await SetRatioAsync(database, b, sites["S02"], 0.20m, cancel);
        var withGap = await RefusedAsync(database, host, command, cancel);
        Assert.DoesNotContain(" at 20", withGap, StringComparison.Ordinal);
        Assert.Contains("sum to exactly 1", withGap, StringComparison.Ordinal);

        var filled = await host.SendAsync(new ReadingCommand(b.Id, [new(ReadingSource.Plant, b.Plant, Gap, 1_001)]), cancel);
        Assert.True(filled.Succeeded, filled.ToString());
        var notOne = await RefusedAsync(database, host, command, cancel);
        Assert.Contains("(sum 0.900000)", notOne, StringComparison.Ordinal);

        await SetRatioAsync(database, b, sites["S02"], 0.30m, cancel);
        await SetRatioAsync(database, b, sites["S03"], null, cancel);
        var partial = await RefusedAsync(database, host, command, cancel);
        Assert.Contains("site S03 has none", partial, StringComparison.Ordinal);

        await SetRatioAsync(database, b, sites["S03"], 0.20m, cancel);
        var settled = await host.SendAsync(command with { }, cancel);
        Assert.True(settled.Succeeded, settled.ToString());
    }

    /// <summary>
    /// A retry after a commit whose answer was lost: the run's commit reaches the server, then the wake-up error is
    /// thrown once in its place, and the retrying strategy runs the command again. The second attempt finds the run
    /// written with the command's write key and writes nothing, so the command returns that key as the run's id, two
    /// transactions started, and the month has exactly one run, with one month of intervals and allocations.
    /// </summary>
    [Fact]
    public async Task SettlementRetryAfterLostCommitWritesOnce()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "settle_retry", cancel);
        var a = Seeded.Tenant("tenant-a");
        await using (var readings = new CommandHost(database))
        {
            await WriteMonthAsync(readings, a, await SitesAsync(database, a.Id, cancel), 1_000, [400, 700, 200], cancel);
        }
        var lost = new LosesTheFirstCommitAnswer();
        await using var host = new CommandHost(database, Quick, lost);
        var command = new SettlementCommand(a.Id, a.Customer, November.FirstDay);

        var run = await host.SendAsync(command, cancel);

        Assert.True(run.Succeeded, run.ToString());
        Assert.Equal(command.WriteKey, run.Value);
        Assert.Equal(1, lost.Lost);
        Assert.Equal(2, host.TransactionsStarted);
        await using var read = database.NewContext(a.Id);
        var runs = await read.SettlementRuns
            .Where(r => r.CustomerId == a.Customer && r.BillingMonth == November.FirstDay).Select(r => r.Id).ToListAsync(cancel);
        Assert.Equal([command.WriteKey], runs);
        Assert.Equal(1_440, await read.SettlementIntervals.CountAsync(cancel));
        Assert.Equal(4_320, await read.Allocations.CountAsync(cancel));
    }

    /// <summary>
    /// SPEC.md section 2's Settlement row: a run reads "one consistent view of the month's fixed ratios and readings: a
    /// reading command that commits while the run reads is seen whole or not at all". Tenant A's November is written
    /// complete on a host of its own, so the two hosts below count only their own transactions. The run starts on a
    /// retrying host; just after its generation query, once, a reading command correcting the plant's and S01's
    /// values at one half-hour (one command, both values) starts in the background on a second retrying host, and the
    /// run is held until that correction has completed, so it commits before the run's consumption query. At SNAPSHOT
    /// the run reads the committed state as of its first read and takes no read locks: the correction does not wait,
    /// and the run does not see it, reading both values at version 1 (1,000 Wh and 400 Wh), and nothing else. Both
    /// commands succeed in one transaction each, and both version-2 rows exist after. The test prints what it saw.
    /// </summary>
    [Fact]
    public async Task RunReadsOneConsistentView()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "settle_view", cancel);
        var a = Seeded.Tenant("tenant-a");
        var sites = await SitesAsync(database, a.Id, cancel);
        await using (var readings = new CommandHost(database))
        {
            await WriteMonthAsync(readings, a, sites, 1_000, [400, 700, 200], cancel);
        }
        var session = new SessionOf();
        await using var corrections = new CommandHost(database, Quick, session);
        Task<CommandResult<int>>? corrected = null;
        var correction = new StartsAnotherCommandAfter(
            command => command.CommandText.Contains("[GenerationReadings]", StringComparison.Ordinal)
                && command.CommandText.Contains("NOT EXISTS", StringComparison.Ordinal),
            () => corrected = corrections.SendAsync(new ReadingCommand(a.Id,
            [
                new(ReadingSource.Plant, a.Plant, Gap, 2_000),
                new(ReadingSource.Site, sites["S01"], Gap, 900),
            ]), CancellationToken.None),
            session, database.ConnectionString, PollTimeout);
        await using var host = new CommandHost(database, Quick, correction);

        var run = await host.SendAsync(new SettlementCommand(a.Id, a.Customer, November.FirstDay), cancel);
        await correction.Other!;
        var correctedResult = await corrected!;

        Assert.False(correction.TimedOut, "The correction did not complete while the run was held.");
        Assert.True(run.Succeeded, run.ToString());
        Assert.True(correctedResult.Succeeded, correctedResult.ToString());
        await using var read = database.NewContext(a.Id);
        var interval = await read.SettlementIntervals.SingleAsync(i => i.SettlementRunId == run.Value && i.IntervalStartUtc == Gap, cancel);
        var s01 = await read.Allocations.SingleAsync(
            x => x.SettlementRunId == run.Value && x.IntervalStartUtc == Gap && x.SiteId == sites["S01"], cancel);
        var seen = (interval.GenerationWh, s01.ConsumptionWh);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"The correction was {(correction.SeenWaiting is null ? "not seen waiting on a lock" : "seen waiting on a lock")}; "
            + $"transactions: the run's {host.TransactionsStarted}, the correction's {corrections.TransactionsStarted}; "
            + $"the run read the plant at {seen.GenerationWh} Wh and S01 at {seen.ConsumptionWh} Wh.");
        Assert.True(seen is (1_000L, 400L),
            $"The run read the plant at {seen.GenerationWh} Wh and S01 at {seen.ConsumptionWh} Wh, not both at version 1.");
        Assert.True(await read.GenerationReadings.AnyAsync(r => r.PlantId == a.Plant && r.IntervalStartUtc == Gap && r.Version == 2, cancel));
        Assert.True(await read.ConsumptionReadings.AnyAsync(r => r.SiteId == sites["S01"] && r.IntervalStartUtc == Gap && r.Version == 2, cancel));
        Assert.Equal((1, 1), (host.TransactionsStarted, corrections.TransactionsStarted));
    }

    /// <summary>
    /// The settlement isolation's cost to another tenant: tenant B's reading command, started in the background just
    /// after tenant A's run reads its consumption, and the run held until tenant B's reading has completed. At SNAPSHOT
    /// the run takes no read locks, so tenant B's reading completes while the run is held, and is never seen waiting
    /// on a lock. The test prints whether it was seen waiting and the time from its start to its completion.
    /// </summary>
    [Fact]
    public async Task ReadingOfAnotherTenantDuringARun()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "settle_cost", cancel);
        var a = Seeded.Tenant("tenant-a");
        var b = Seeded.Tenant("tenant-b");
        var sites = await SitesAsync(database, a.Id, cancel);
        await using (var readings = new CommandHost(database))
        {
            await WriteMonthAsync(readings, a, sites, 1_000, [400, 700, 200], cancel);
        }
        var session = new SessionOf();
        await using var tenantB = new CommandHost(database, Quick, session);
        Task<CommandResult<int>>? reading = null;
        TimeSpan? completedAt = null;
        StartsAnotherCommandAfter? during = null;
        during = new StartsAnotherCommandAfter(
            command => command.CommandText.Contains("[ConsumptionReadings]", StringComparison.Ordinal)
                && command.CommandText.Contains("NOT EXISTS", StringComparison.Ordinal),
            async () =>
            {
                reading = tenantB.SendAsync(new ReadingCommand(b.Id, [new(ReadingSource.Plant, b.Plant, Gap, 1_001)]), CancellationToken.None);
                await reading;
                completedAt = during!.Clock.Elapsed;
            },
            session, database.ConnectionString, PollTimeout);
        await using var host = new CommandHost(database, Quick, during);

        var run = await host.SendAsync(new SettlementCommand(a.Id, a.Customer, November.FirstDay), cancel);
        await during.Other!;
        var written = await reading!;

        var took = completedAt!.Value;
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Tenant B's reading during tenant A's run: seen waiting on a lock: {(during.SeenWaiting is null ? "no" : "yes")}; "
            + $"start to completion {took.TotalMilliseconds:F0} ms.");
        Assert.False(during.TimedOut, "Tenant B's reading did not complete while tenant A's run was held.");
        Assert.Null(during.SeenWaiting);
        Assert.True(run.Succeeded, run.ToString());
        Assert.True(written.Succeeded, written.ToString());
    }

    /// <summary>
    /// Two tenants' settlements of one month at once: tenant A's run is held just after its write-key check (its first
    /// read of <c>SettlementRuns</c>), and tenant B's whole settlement runs in that gap on a host of its own. At
    /// SNAPSHOT tenant A's check takes no lock on <c>SettlementRuns</c>, so tenant B's run writes and commits while A
    /// is held; then A goes on. Both succeed, in one transaction each.
    /// </summary>
    [Fact]
    public async Task SettlementsOfTwoTenantsDoNotWaitOnEachOther()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "settle_two", cancel);
        var a = Seeded.Tenant("tenant-a");
        var b = Seeded.Tenant("tenant-b");
        await using (var readings = new CommandHost(database))
        {
            await WriteMonthAsync(readings, a, await SitesAsync(database, a.Id, cancel), 1_000, [400, 700, 200], cancel);
            await WriteMonthAsync(readings, b, await SitesAsync(database, b.Id, cancel), 1_001, [600, 250, 400], cancel);
        }
        var session = new SessionOf();
        await using var tenantB = new CommandHost(database, Quick, session);
        Task<CommandResult<Guid>>? runB = null;
        var hold = new StartsAnotherCommandAfter(
            command => command.CommandText.Contains("FROM [SettlementRuns]", StringComparison.Ordinal),
            () => runB = tenantB.SendAsync(new SettlementCommand(b.Id, b.Customer, November.FirstDay), CancellationToken.None),
            session, database.ConnectionString, PollTimeout);
        await using var host = new CommandHost(database, Quick, hold);

        var runA = await host.SendAsync(new SettlementCommand(a.Id, a.Customer, November.FirstDay), cancel);
        await hold.Other!;
        var settledB = await runB!;

        Assert.False(hold.TimedOut, "Tenant B's settlement did not complete while tenant A's run was held.");
        Assert.True(runA.Succeeded, runA.ToString());
        Assert.True(settledB.Succeeded, settledB.ToString());
        Assert.Equal((1, 1), (host.TransactionsStarted, tenantB.TransactionsStarted));
    }

    /// <summary>
    /// The lock scope of a settlement's write: tenant A's run is held after all its writes, just before its commit,
    /// while it holds every lock its inserts took. Its session's locks are read there from <c>sys.dm_tran_locks</c>,
    /// counted by resource type and mode, and written to the test's output. A write of thousands of rows can make SQL
    /// Server escalate its row locks to a lock on the whole table, which would hold every other tenant's write to that
    /// table until this one commits: no lock on <c>Allocations</c> or <c>SettlementIntervals</c> as a whole is more than
    /// the intent lock (<c>IX</c>) every insert takes. Then tenant B's whole settlement runs on a host of its own while
    /// A is held, and completes, never seen waiting on a lock.
    /// </summary>
    [Fact]
    public async Task SettlementWriteLeavesOtherTenantsFree()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "settle_locks", cancel);
        var a = Seeded.Tenant("tenant-a");
        var b = Seeded.Tenant("tenant-b");
        await using (var readings = new CommandHost(database))
        {
            await WriteMonthAsync(readings, a, await SitesAsync(database, a.Id, cancel), 1_000, [400, 700, 200], cancel);
            await WriteMonthAsync(readings, b, await SitesAsync(database, b.Id, cancel), 1_001, [600, 250, 400], cancel);
        }
        var session = new SessionOf();
        await using var tenantB = new CommandHost(database, Quick, session);
        Task<CommandResult<Guid>>? runB = null;
        var held = new List<(string Type, string Mode, string? Table, int Count)>();
        var hold = new StartsAnotherCommandBeforeCommit(
            () => runB = tenantB.SendAsync(new SettlementCommand(b.Id, b.Customer, November.FirstDay), CancellationToken.None),
            session, database.ConnectionString, PollTimeout,
            first: async transaction =>
            {
                await using var query = transaction.Connection!.CreateCommand();
                query.Transaction = transaction;
                query.CommandText = """
                    SELECT l.resource_type, l.request_mode, t.name, COUNT(*)
                    FROM sys.dm_tran_locks AS l
                    LEFT JOIN sys.tables AS t ON l.resource_type = 'OBJECT' AND t.object_id = l.resource_associated_entity_id
                    WHERE l.request_session_id = @@SPID AND l.resource_database_id = DB_ID()
                    GROUP BY l.resource_type, l.request_mode, t.name
                    """;
                await using var reader = await query.ExecuteReaderAsync(CancellationToken.None);
                while (await reader.ReadAsync(CancellationToken.None))
                {
                    held.Add((reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetInt32(3)));
                }
            });
        await using var host = new CommandHost(database, Quick, hold);

        var runA = await host.SendAsync(new SettlementCommand(a.Id, a.Customer, November.FirstDay), cancel);
        await hold.Other!;
        var settledB = await runB!;

        var output = TestContext.Current.TestOutputHelper;
        foreach (var type in held.GroupBy(l => l.Type).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            output?.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"Tenant A's locks before its commit, {type.Key}: {type.Sum(l => l.Count)} ({string.Join(", ", type.GroupBy(l => l.Mode).OrderBy(g => g.Key, StringComparer.Ordinal).Select(m => $"{m.Key} {m.Sum(l => l.Count)}"))})."));
        }
        var tables = held.Where(l => l.Type == "OBJECT" && l.Table is "Allocations" or "SettlementIntervals").ToList();
        output?.WriteLine("Tenant A's locks on a whole table it wrote: "
            + (tables.Count == 0 ? "none" : string.Join(", ", tables.Select(l => $"{l.Table} {l.Mode}"))) + ".");
        output?.WriteLine($"Tenant B's settlement during tenant A's held commit: seen waiting on a lock: {(hold.SeenWaiting is null ? "no" : "yes")}.");
        Assert.Contains(held, l => l.Type == "KEY" && l.Mode == "X");
        Assert.All(tables, l => Assert.Equal("IX", l.Mode));
        Assert.False(hold.TimedOut, "Tenant B's settlement did not complete while tenant A's commit was held.");
        Assert.Null(hold.SeenWaiting);
        Assert.True(runA.Succeeded, runA.ToString());
        Assert.True(settledB.Succeeded, settledB.ToString());
    }

    /// <summary>
    /// Every constraint stays checked and trusted after the commands' writes: tenant A's month written through the
    /// reading command and settled, on SQL Server as the API configures it. Then the database's foreign keys
    /// (<c>sys.foreign_keys</c>) and check constraints (<c>sys.check_constraints</c>) are read: there is at least one of
    /// each, and none is disabled (<c>is_disabled</c>) or no longer trusted (<c>is_not_trusted</c>), which a write
    /// past a constraint's check leaves it. The count read, by kind and by table, is written to the test's output.
    /// </summary>
    [Fact]
    public async Task ConstraintsStayTrustedAfterTheWrites()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "settle_trusted", cancel);
        await using var host = new CommandHost(database, Quick);
        var a = Seeded.Tenant("tenant-a");
        await WriteMonthAsync(host, a, await SitesAsync(database, a.Id, cancel), 1_000, [400, 700, 200], cancel);
        var run = await host.SendAsync(new SettlementCommand(a.Id, a.Customer, November.FirstDay), cancel);
        Assert.True(run.Succeeded, run.ToString());

        var constraints = new List<(string Kind, string Name, string Table, bool NotTrusted, bool Disabled)>();
        await using (var connection = new SqlConnection(database.ConnectionString))
        {
            await connection.OpenAsync(cancel);
            await using var query = connection.CreateCommand();
            query.CommandText = """
                SELECT 'foreign key', name, OBJECT_NAME(parent_object_id), is_not_trusted, is_disabled FROM sys.foreign_keys
                UNION ALL
                SELECT 'check constraint', name, OBJECT_NAME(parent_object_id), is_not_trusted, is_disabled FROM sys.check_constraints
                """;
            await using var reader = await query.ExecuteReaderAsync(cancel);
            while (await reader.ReadAsync(cancel))
            {
                constraints.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3), reader.GetBoolean(4)));
            }
        }

        var output = TestContext.Current.TestOutputHelper;
        foreach (var kind in constraints.GroupBy(c => c.Kind).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            output?.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"Constraints read, {kind.Key}: {kind.Count()} ({string.Join(", ", kind.GroupBy(c => c.Table).OrderBy(g => g.Key, StringComparer.Ordinal).Select(t => $"{t.Key} {t.Count()}"))})."));
        }
        var broken = constraints.Where(c => c.NotTrusted || c.Disabled).ToList();
        output?.WriteLine("Not trusted or disabled: "
            + (broken.Count == 0 ? "none" : string.Join(", ", broken.Select(c => $"{c.Name} ({(c.Disabled ? "disabled" : "not trusted")})"))) + ".");
        Assert.Contains(constraints, c => c.Kind == "foreign key");
        Assert.Contains(constraints, c => c.Kind == "check constraint");
        Assert.Empty(broken);
    }

    /// <summary>The command's <c>InvalidRatios</c> message, after checking it names the month and every site and wrote nothing.</summary>
    private static async Task<string> RefusedAsync(
        TestDatabase database, CommandHost host, SettlementCommand command, CancellationToken cancel)
    {
        var before = await database.TableStatesAsync(cancel);
        var copy = command with { };
        Assert.NotEqual(Guid.Empty, copy.WriteKey);
        Assert.NotEqual(command.WriteKey, copy.WriteKey);
        var result = await host.SendAsync(copy, cancel);
        Assert.Equal((CommandErrorCode?)CommandErrorCode.InvalidRatios, result.Error?.Code);
        var message = result.Error!.Message;
        Assert.StartsWith("Billing month 2026-11: ", message, StringComparison.Ordinal);
        foreach (var code in new[] { "S01", "S02", "S03" })
        {
            Assert.Contains(code, message, StringComparison.Ordinal);
        }
        Assert.Equal(before, await database.TableStatesAsync(cancel));
        return message;
    }

    /// <summary>
    /// Checks the run's stored rows: the run itself, one interval per half-hour of the month, and one allocation per
    /// site per half-hour, each site's the same (consumption, PPA, top-up) in every half-hour.
    /// </summary>
    private static async Task AssertRunAsync(TestDatabase database, Seeded.TenantIds tenant, Dictionary<string, Guid> sites,
        Guid runId, long generationWh, long surplusWh, long intervalSurplusWh,
        Dictionary<string, (long ConsumptionWh, long PpaWh, long TopUpWh)> perSite, CancellationToken cancel)
    {
        await using var read = database.NewContext(tenant.Id);
        var run = await read.SettlementRuns.SingleAsync(cancel);
        Assert.Equal((runId, tenant.Id, tenant.Customer, November.FirstDay, generationWh, surplusWh),
            (run.Id, run.TenantId, run.CustomerId, run.BillingMonth, run.GenerationWh, run.SurplusWh));

        var intervals = await read.SettlementIntervals.Where(i => i.SettlementRunId == runId).ToListAsync(cancel);
        Assert.Equal(November.HalfHours(), intervals.Select(i => i.IntervalStartUtc).Order());
        Assert.All(intervals, i => Assert.Equal((tenant.Id, generationWh / 1_440, intervalSurplusWh), (i.TenantId, i.GenerationWh, i.SurplusWh)));
        // Rule E6 on the rows: the run's stored surplus is the sum of its stored intervals'.
        Assert.Equal(run.SurplusWh, intervals.Sum(i => i.SurplusWh));

        var allocations = await read.Allocations.Where(x => x.SettlementRunId == runId).ToListAsync(cancel);
        Assert.Equal(4_320, allocations.Count);
        var code = sites.ToDictionary(s => s.Value, s => s.Key);
        Assert.All(allocations, x => Assert.Equal(
            (tenant.Id, perSite[code[x.SiteId]]),
            (x.TenantId, (x.ConsumptionWh, x.PpaWh, x.TopUpWh))));
        foreach (var site in sites.Values)
        {
            Assert.Equal(November.HalfHours(),
                allocations.Where(x => x.SiteId == site).Select(x => x.IntervalStartUtc).Order());
        }
    }

    /// <summary>Sets the site's November ratio as a scenario would, or with null removes it.</summary>
    private static async Task SetRatioAsync(
        TestDatabase database, Seeded.TenantIds tenant, Guid site, decimal? ratio, CancellationToken cancel)
    {
        await using var context = database.NewContext(tenant.Id);
        var row = await context.FixedRatios.SingleOrDefaultAsync(r => r.SiteId == site && r.BillingMonth == November.FirstDay, cancel);
        if (ratio is null)
        {
            context.FixedRatios.Remove(row!);
        }
        else if (row is null)
        {
            context.FixedRatios.Add(new FixedRatio
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                SiteId = site,
                BillingMonth = November.FirstDay,
                Ratio = ratio.Value,
            });
        }
        else
        {
            row.Ratio = ratio.Value;
        }
        await context.SaveChangesAsync(cancel);
    }

    private static int Count(string text, string part)
    {
        var count = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + 1, StringComparison.Ordinal))
        {
            count++;
        }
        return count;
    }
}
