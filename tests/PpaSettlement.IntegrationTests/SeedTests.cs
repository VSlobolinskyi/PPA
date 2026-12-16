using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core;
using PpaSettlement.Data;

namespace PpaSettlement.IntegrationTests;

[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class SeedTests(SqlServerFixture sql)
{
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
        string[] referenceTables = ["Tenants", "Customers", "Plants", "Contracts", "Sites", "FixedRatios"];
        Assert.All(rows.Where(t => !referenceTables.Contains(t.Key)), t => Assert.Equal(0, t.Value));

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
    /// Two seed runs started at once on one empty database write the reference data once: the test holds the seed's
    /// lock while both runs start, so both are under way together, then lets go. One run writes, the other waits for
    /// its commit, finds the tenants and writes nothing, and the database holds one set of reference data. Both runs
    /// are configured as the seed job configures them, so the lock and the transaction run inside the retrying
    /// execution strategy.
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
            await using var first = database.NewSeedContext();
            await using var second = database.NewSeedContext();
            var runs = new[]
            {
                Task.Run(() => ReferenceDataSeed.RunAsync(first, runsLockTimeout, cancel), cancel),
                Task.Run(() => ReferenceDataSeed.RunAsync(second, runsLockTimeout, cancel), cancel),
            };
            bothWaited = await SeedLockHolder.WaitForWaitersAsync(database, 2, watchLimit, cancel);
            await holder.ReleaseAsync(cancel);
            results = await Task.WhenAll(runs);
        }

        // Checked after the runs, so a run's own failure is the one reported when both happen.
        Assert.True(bothWaited, "The two runs were not both seen waiting on the seed's lock, so they did not overlap.");
        Assert.Equal([SeedResult.Written, SeedResult.TenantExists], results.Order());
        Assert.Equal(expected, await database.TableStatesAsync(cancel));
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
