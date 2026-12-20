using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PpaSettlement.Core;
using PpaSettlement.Data;
using PpaSettlement.Data.Resilience;
using PpaSettlement.Data.Seeding;
using PpaSettlement.IntegrationTests.Commands;
using PpaSettlement.IntegrationTests.Fixtures;
using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests.Seed;

[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class SeedTests(SqlServerFixture sql)
{
    /// <summary>The reference data's tables, which the seed writes directly; every other table is the commands'.</summary>
    private static readonly string[] ReferenceTables = ["Tenants", "Customers", "Plants", "Contracts", "Sites", "FixedRatios"];

    /// <summary>The chain's steps for each tenant, in the order the seed sends them.</summary>
    private static readonly string[] ChainSteps =
    [
        "readings", "settlement", "invoicing", "approval",
        "corrected reading", "settlement of the correction", "invoicing of the correction", "approval of the correction",
    ];

    /// <summary>
    /// SPEC.md section 2, "The seed job": on an empty migrated database the whole seed writes the reference data, then
    /// for each tenant its chain through the four commands (a month of readings, its run, invoice and approval, then
    /// one corrected reading and the correction's run, invoice and approval, rule I5), reporting each step in order. A
    /// second run finds a tenant and writes nothing, every table's rows unchanged.
    /// </summary>
    [Fact]
    public async Task SeedWritesTheChain()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.MigratedAsync(sql, "seed_chain", cancel);
        await using var host = new CommandHost(database, RetryPolicy.Seed);
        var steps = new List<SeedStep>();

        Assert.Equal(SeedResult.Written, await SeedChain.RunAsync(host.Scopes, steps.Add, cancel));

        await AssertOneChainAsync(database, cancel);
        var expectedSteps = new[] { ((string?)null, "reference data") }
            .Concat(new[] { "tenant-a", "tenant-b" }.SelectMany(key => ChainSteps.Select(step => ((string?)key, step))));
        Assert.Equal(expectedSteps, steps.Select(s => (s.TenantKey, s.Step)));

        var written = await database.TableStatesAsync(cancel);
        Assert.Equal(SeedResult.TenantExists, await SeedChain.RunAsync(host.Scopes, onStep: null, cancel));
        Assert.Equal(written, await database.TableStatesAsync(cancel));
    }

    /// <summary>
    /// SPEC.md section 2: a deadlock's victim "is run again from the start, in a new transaction, where the program
    /// running it retries the database's transient errors (the seed job does ...)". SQL Server's error 1205 is
    /// injected into the first attempt of tenant A's first settlement, at its run's insert, before the database is
    /// reached; the seed runs as the seed job does, each command on its own on the seed's retrying context, so the
    /// command's frame runs the settlement again and the seed writes the whole chain, one run per settlement step.
    /// </summary>
    [Fact]
    public async Task SeedRetriesADeadlockedCommand()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.MigratedAsync(sql, "seed_deadlock", cancel);
        var deadlock = new DeadlockOnFirstRunInsert(Seeded.Tenant("tenant-a").Id);
        await using var host = new CommandHost(database, RetryPolicy.Seed, deadlock);

        Assert.Equal(SeedResult.Written, await SeedChain.RunAsync(host.Scopes, onStep: null, cancel));

        Assert.Equal(1, deadlock.Injected);
        await AssertOneChainAsync(database, cancel);
    }

    /// <summary>
    /// SPEC.md section 2, "The seed job": on an empty database it writes both tenants' customers, plants, contracts,
    /// sites and fixed ratios, tenant B's designated-site contract with its site S01 (written across the
    /// contract-site cycle); a second run writes nothing, every table's rows unchanged, and reports that a tenant
    /// exists.
    /// </summary>
    [Fact]
    public async Task SeedWritesReferenceDataOnce()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.MigratedAsync(sql, "seed", cancel);

        await using (var context = database.NewContext())
        {
            Assert.Equal(SeedResult.Written, await ReferenceDataSeed.RunAsync(context, cancel));
        }

        var written = await database.TableStatesAsync(cancel);
        var rows = written.ToDictionary(t => t.Key, t => t.Value.Rows);
        Assert.Equal(2, rows["Tenants"]);
        Assert.Equal(2, rows["Customers"]);
        Assert.Equal(2, rows["Plants"]);
        Assert.Equal(2, rows["Contracts"]);
        Assert.Equal(6, rows["Sites"]);
        Assert.Equal(3, rows["FixedRatios"]);
        Assert.All(rows.Where(t => !ReferenceTables.Contains(t.Key)), t => Assert.Equal(0, t.Value));

        await using (var read = database.NewContext())
        {
            var tenants = await read.Tenants.ToDictionaryAsync(t => t.Key, t => t.Id, cancel);
            Assert.Equal(["tenant-a", "tenant-b"], tenants.Keys.Order(StringComparer.Ordinal));

            read.CurrentTenantId = tenants["tenant-a"];
            var contractA = await read.Contracts.SingleAsync(cancel);
            Assert.Equal((RemainderMode.LargestRemainder, (Guid?)null), (contractA.RemainderMode, contractA.RemainderSiteId));
            Assert.Equal(["S01", "S02", "S03"], await read.Sites.Select(s => s.Code).OrderBy(c => c).ToListAsync(cancel));
            Assert.Empty(await read.FixedRatios.ToListAsync(cancel));

            read.CurrentTenantId = tenants["tenant-b"];
            var contractB = await read.Contracts.SingleAsync(cancel);
            var s01 = await read.Sites.SingleAsync(s => s.Code == "S01", cancel);
            Assert.Equal((RemainderMode.DesignatedSite, (Guid?)s01.Id), (contractB.RemainderMode, contractB.RemainderSiteId));
            Assert.Equal(3, await read.FixedRatios.CountAsync(cancel));
        }

        await using (var again = database.NewContext())
        {
            Assert.Equal(SeedResult.TenantExists, await ReferenceDataSeed.RunAsync(again, cancel));
        }
        var after = await database.TableStatesAsync(cancel);
        Assert.Equal(written, after);
    }

    /// <summary>
    /// Two whole seed runs started at once on one empty database write the reference data and the chain once: the
    /// test holds the seed's lock while both runs start, so both are under way together, then lets go. One run writes
    /// the reference data; the other waits for its commit, finds the tenants and writes nothing, so it writes no chain
    /// either. The database holds one set of reference data, the same rows as a database the reference data alone was
    /// written to, and one chain per tenant (two runs, not four). The chain's rows are counted, not compared with
    /// another database's: their ids, write keys and times differ on every run. Both runs are configured as the seed
    /// job configures them, so the lock, the transaction and each command run inside the retrying execution strategy.
    /// </summary>
    [Fact]
    public async Task TwoSeedRunsAtOnceWriteOnce()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.MigratedAsync(sql, "seed_race", cancel);
        await using var once = await TestDatabase.MigratedAsync(sql, "seed_once", cancel);
        await using (var context = once.NewContext())
        {
            Assert.Equal(SeedResult.Written, await ReferenceDataSeed.RunAsync(context, cancel));
        }
        var expected = await once.TableStatesAsync(cancel);

        // The runs wait for the lock far longer than the test waits to see them queued, so a slow machine fails on the
        // waiters' check below, never on a run's lock timeout.
        var runsLockTimeout = TimeSpan.FromMinutes(2);
        var watchLimit = TimeSpan.FromSeconds(20);
        SeedResult[] results;
        bool bothWaited;
        await using (var holder = await SeedLockHolder.TakeAsync(database, cancel))
        {
            await using var first = new CommandHost(database, RetryPolicy.Seed);
            await using var second = new CommandHost(database, RetryPolicy.Seed);
            var runs = new[]
            {
                Task.Run(() => SeedChain.RunAsync(first.Scopes, runsLockTimeout, onStep: null, cancel), cancel),
                Task.Run(() => SeedChain.RunAsync(second.Scopes, runsLockTimeout, onStep: null, cancel), cancel),
            };
            bothWaited = await SeedLockHolder.WaitForWaitersAsync(database, 2, watchLimit, cancel);
            await holder.ReleaseAsync(cancel);
            results = await Task.WhenAll(runs);
        }

        // Checked after the runs, so a run's own failure is the one reported when both happen.
        Assert.True(bothWaited, "The two runs were not both seen waiting on the seed's lock, so they did not overlap.");
        Assert.Equal([SeedResult.Written, SeedResult.TenantExists], results.Order());
        var states = await database.TableStatesAsync(cancel);
        Assert.All(ReferenceTables, table => Assert.Equal(expected[table], states[table]));
        await AssertOneChainAsync(database, cancel);
    }

    /// <summary>
    /// A run whose lock is not granted within its timeout fails with a <see cref="SeedLockTimeoutException"/> saying
    /// so, and writes nothing; configured as the seed job is, the retrying strategy does not run it again for that.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeedLockNotGrantedWritesNothing(bool asTheSeedJob)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.MigratedAsync(sql, "seed_locked", cancel);
        var before = await database.TableStatesAsync(cancel);

        await using (var holder = await SeedLockHolder.TakeAsync(database, cancel))
        await using (var context = asTheSeedJob ? database.NewSeedContext() : database.NewContext())
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            var error = await Assert.ThrowsAsync<SeedLockTimeoutException>(
                () => ReferenceDataSeed.RunAsync(context, TimeSpan.FromSeconds(1), cancel));
            Assert.Contains("lock", error.Message, StringComparison.Ordinal);
            Assert.Contains("not granted", error.Message, StringComparison.Ordinal);
            // One wait for the lock, not one per retry.
            Assert.True(started.Elapsed < TimeSpan.FromSeconds(15), $"the run took {started.Elapsed}");
        }

        Assert.Equal(before, await database.TableStatesAsync(cancel));
        Assert.All(before.Values, t => Assert.Equal(0, t.Rows));
    }

    /// <summary>
    /// The database holds exactly one chain per tenant, as the seed writes it: 1,440 readings of the plant and of each
    /// site at version 1 and one at version 2, the corrected site's at the corrected half-hour; two runs of November,
    /// the second after the first; two issued invoices, <c>-1</c> priced from the first run and <c>-2</c> from the
    /// second, correcting <c>-1</c>; and two approvals by the seed's approver, one each. The correction moves only the
    /// corrected site's PPA line, by the Wh it lowered the reading, and the surplus by as much: at the corrected
    /// half-hour every site is covered before and after.
    /// </summary>
    private static async Task AssertOneChainAsync(TestDatabase database, CancellationToken cancel)
    {
        var data = ReferenceDataSeed.Build();
        var lowered = SeedChain.ConsumptionWh(1, SeedChain.CorrectedIntervalUtc) - SeedChain.CorrectedWh;
        foreach (var tenant in data.Tenants)
        {
            await using var read = database.NewContext(tenant.Id);
            var sites = data.Sites.Where(s => s.TenantId == tenant.Id).ToDictionary(s => s.Code, s => s.Id, StringComparer.Ordinal);
            Assert.Equal("S02", sites.Keys.Order(StringComparer.Ordinal).ElementAt(1));
            Assert.Equal(1_440, await read.GenerationReadings.CountAsync(r => r.Version == 1, cancel));
            Assert.Equal(1_440, await read.GenerationReadings.CountAsync(cancel));
            foreach (var site in sites.Values)
            {
                Assert.Equal(1_440, await read.ConsumptionReadings.CountAsync(r => r.SiteId == site && r.Version == 1, cancel));
            }
            var corrected = Assert.Single(await read.ConsumptionReadings.Where(r => r.Version != 1).ToListAsync(cancel));
            Assert.Equal((sites[SeedChain.CorrectedSiteCode], 2, SeedChain.CorrectedIntervalUtc, SeedChain.CorrectedWh),
                (corrected.SiteId, corrected.Version, corrected.IntervalStartUtc, corrected.EnergyWh));

            var runs = await read.SettlementRuns.OrderBy(r => r.CreatedAtUtc).ToListAsync(cancel);
            Assert.Equal(2, runs.Count);
            Assert.All(runs, r => Assert.Equal(ReferenceDataSeed.BillingMonth, r.BillingMonth));
            Assert.True(runs[0].CreatedAtUtc < runs[1].CreatedAtUtc, "the correction's run is not the later one");

            var invoices = await read.Invoices.OrderBy(i => i.Number).ToListAsync(cancel);
            Assert.Equal([$"{tenant.Key}-202611-C01-1", $"{tenant.Key}-202611-C01-2"], invoices.Select(i => i.Number));
            Assert.Equal(((Guid?)null, runs[0].Id), (invoices[0].CorrectsInvoiceId, invoices[0].SettlementRunId));
            Assert.Equal(((Guid?)invoices[0].Id, runs[1].Id), (invoices[1].CorrectsInvoiceId, invoices[1].SettlementRunId));

            var approvals = await read.Approvals.ToListAsync(cancel);
            Assert.Equal(invoices.Select(i => i.Id).Order(), approvals.Select(a => a.InvoiceId).Order());
            Assert.All(approvals, a => Assert.Equal(SeedChain.Approver, a.ApprovedBy));

            var lines = await read.InvoiceLines
                .Join(read.Sites, l => l.SiteId, s => s.Id, (l, s) => new { l.InvoiceId, s.Code, l.Kind, l.EnergyWh, l.AmountYen })
                .ToListAsync(cancel);
            var original = lines.Where(l => l.InvoiceId == invoices[0].Id).ToDictionary(l => (l.Code, l.Kind));
            var correction = lines.Where(l => l.InvoiceId == invoices[1].Id).ToDictionary(l => (l.Code, l.Kind));
            Assert.True(original.Keys.ToHashSet().SetEquals(correction.Keys), "the two invoices' lines are not of the same sites and kinds");
            var moved = original.Keys.Where(k => original[k].EnergyWh != correction[k].EnergyWh).ToList();
            Assert.Equal([(SeedChain.CorrectedSiteCode, LineKind.Ppa)], moved);
            Assert.Equal(lowered, original[moved[0]].EnergyWh - correction[moved[0]].EnergyWh);
            Assert.All(original.Keys.Except(moved), k => Assert.Equal(original[k].AmountYen, correction[k].AmountYen));
            Assert.Equal(runs[0].SurplusWh + lowered, runs[1].SurplusWh);
        }
    }

    /// <summary>
    /// Fails the first insert of a settlement run under <paramref name="tenant"/> with SQL Server's deadlock error
    /// (1205), once, before the database is reached; every later command goes through.
    /// </summary>
    private sealed class DeadlockOnFirstRunInsert(Guid tenant) : DbCommandInterceptor
    {
        private const string Deadlock =
            "Transaction (Process ID 64) was deadlocked on lock resources with another process and has been chosen as the deadlock victim. Rerun the transaction.";

        private int _injected;

        /// <summary>How many commands it has failed: 1 once it has.</summary>
        public int Injected => Volatile.Read(ref _injected);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            ThrowOnce(command, eventData);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            ThrowOnce(command, eventData);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        private void ThrowOnce(DbCommand command, CommandEventData eventData)
        {
            if (eventData.Context is SettlementDbContext { CurrentTenantId: { } current } && current == tenant
                && command.CommandText.Contains("INSERT INTO [SettlementRuns]", StringComparison.Ordinal)
                && Interlocked.CompareExchange(ref _injected, 1, 0) == 0)
            {
                throw SqlErrors.Create(1205, 13, WakeUpError.Server, Deadlock);
            }
        }
    }

    /// <summary>
    /// The seed's lock held by the test on a connection of its own, in a transaction, as a run holds it; released by
    /// <see cref="ReleaseAsync"/> or on dispose.
    /// </summary>
    private sealed class SeedLockHolder : IAsyncDisposable
    {
        private readonly SqlConnection _connection;
        private SqlTransaction? _transaction;

        private SeedLockHolder(SqlConnection connection, SqlTransaction transaction)
        {
            _connection = connection;
            _transaction = transaction;
        }

        public static async Task<SeedLockHolder> TakeAsync(TestDatabase database, CancellationToken cancel)
        {
            var connection = new SqlConnection(database.ConnectionString);
            await connection.OpenAsync(cancel);
            var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancel);
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', " +
                "@LockOwner = N'Transaction', @LockTimeout = 0; SELECT @result;";
            command.Parameters.AddWithValue("@resource", ReferenceDataSeed.LockResource);
            var result = (int)(await command.ExecuteScalarAsync(cancel))!;
            Assert.Equal(0, result);
            return new SeedLockHolder(connection, transaction);
        }

        /// <summary>
        /// Waits until <paramref name="count"/> requests for an application lock on the database wait behind this one,
        /// for at most <paramref name="limit"/>: true once they do, false if the limit passes first.
        /// </summary>
        public static async Task<bool> WaitForWaitersAsync(
            TestDatabase database, int count, TimeSpan limit, CancellationToken cancel)
        {
            await using var watcher = new SqlConnection(database.ConnectionString);
            await watcher.OpenAsync(cancel);
            await using var command = watcher.CreateCommand();
            command.CommandText =
                "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = N'APPLICATION' " +
                "AND request_status = N'WAIT' AND resource_database_id = DB_ID();";
            var deadline = DateTime.UtcNow + limit;
            while (DateTime.UtcNow < deadline)
            {
                if ((int)(await command.ExecuteScalarAsync(cancel))! >= count)
                {
                    return true;
                }
                await Task.Delay(TimeSpan.FromMilliseconds(50), cancel);
            }
            return false;
        }

        public async Task ReleaseAsync(CancellationToken cancel)
        {
            if (_transaction is not null)
            {
                await _transaction.RollbackAsync(cancel);
                await _transaction.DisposeAsync();
                _transaction = null;
            }
        }

        public async ValueTask DisposeAsync()
        {
            await ReleaseAsync(CancellationToken.None);
            await _connection.DisposeAsync();
        }
    }
}
