using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PpaSettlement.Data;
using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Resilience;
using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests.Commands;

/// <summary>
/// The reading command on a seeded database (SPEC.md section 2, <c>GenerationReading</c>, <c>ConsumptionReading</c>
/// and the Reading row): each value written at the next version of its plant or site and half-hour, a correction a new
/// row, a retry after a commit whose answer was lost writing nothing again, and two commands at one version leaving
/// the second's values unwritten.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class ReadingCommandTests(SqlServerFixture sql)
{
    private static readonly DateTime Start = new(2026, 11, 10, 3, 0, 0, DateTimeKind.Utc);

    /// <summary>Three retries, 50 ms apart, well inside a 30-second budget.</summary>
    private static readonly RetryPolicy Quick = new(
        Budget: TimeSpan.FromSeconds(30),
        Delays: [TimeSpan.FromMilliseconds(50)],
        MaxRetryCount: 3,
        MinimumAttempt: TimeSpan.FromMilliseconds(100));

    /// <summary>
    /// Tenant A's plant value and a value for each of its three sites, on a database with no reading: four readings
    /// at version 1, each the tenant's, with the value given; the command returns 4. Tenant A's own plant and sites
    /// are found, so this is also the reading command's own-ids case of <c>UnknownIdIsNotFound</c>.
    /// </summary>
    [Fact]
    public async Task FirstReadingIsVersionOne()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "reading_first", cancel);
        await using var host = new CommandHost(database);
        var a = Seeded.Tenant("tenant-a");
        var sites = await SitesAsync(database, a.Id, cancel);
        Assert.Equal(3, sites.Count);

        var command = new ReadingCommand(a.Id,
        [
            new(ReadingSource.Plant, a.Plant, Start, 1_000),
            .. sites.Select((site, i) => new ReadingValue(ReadingSource.Site, site, Start, 300 + i)),
        ]);
        var written = await host.SendAsync(command, cancel);

        Assert.True(written.Succeeded, written.ToString());
        Assert.Equal(4, written.Value);
        await using var read = database.NewContext(a.Id);
        var generation = Assert.Single(await read.GenerationReadings.ToListAsync(cancel));
        Assert.Equal((command.WriteKey, a.Id, a.Plant, Start, 1, 1_000L),
            (generation.Id, generation.TenantId, generation.PlantId, generation.IntervalStartUtc, generation.Version, generation.EnergyWh));
        var consumption = await read.ConsumptionReadings.OrderBy(r => r.EnergyWh).ToListAsync(cancel);
        Assert.Equal(
            sites.Select((site, i) => (a.Id, site, Start, 1, 300L + i)),
            consumption.Select(r => (r.TenantId, r.SiteId, r.IntervalStartUtc, r.Version, r.EnergyWh)));
    }

    /// <summary>
    /// A second command for one site's half-hour writes version 2 beside version 1, which keeps every column as it
    /// was; the highest version holds the corrected value.
    /// </summary>
    [Fact]
    public async Task CorrectionIsNextVersion()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "reading_correction", cancel);
        await using var host = new CommandHost(database);
        var a = Seeded.Tenant("tenant-a");

        var first = await host.SendAsync(new ReadingCommand(a.Id,
            [new(ReadingSource.Plant, a.Plant, Start, 1_000), new(ReadingSource.Site, a.Site, Start, 400)]), cancel);
        Assert.True(first.Succeeded, first.ToString());
        var original = Columns(Assert.Single(await ReadingsAsync(database, a, cancel)));

        var corrected = await host.SendAsync(new ReadingCommand(a.Id, [new(ReadingSource.Site, a.Site, Start, 450)]), cancel);

        Assert.True(corrected.Succeeded, corrected.ToString());
        Assert.Equal(1, corrected.Value);
        var versions = await ReadingsAsync(database, a, cancel);
        Assert.Equal([1, 2], versions.Select(r => r.Version));
        Assert.Equal(original, Columns(versions[0]));
        Assert.Equal(450, versions.MaxBy(r => r.Version)!.EnergyWh);
    }

    /// <summary>
    /// A retry after a commit whose answer was lost: the commit reaches the server, then the wake-up error is thrown
    /// once in its place, and the retrying strategy runs the command again. The second attempt finds the reading
    /// written with the command's write key and writes nothing, so the command succeeds with the count of its values,
    /// two transactions started, and each half-hour it names has exactly one version.
    /// </summary>
    [Fact]
    public async Task ReadingRetryAfterLostCommitWritesOnce()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "reading_retry", cancel);
        var lost = new LosesTheFirstCommitAnswer();
        await using var host = new CommandHost(database, Quick, lost);
        var a = Seeded.Tenant("tenant-a");
        var sites = await SitesAsync(database, a.Id, cancel);
        var before = await database.TableStatesAsync(cancel);

        var written = await host.SendAsync(new ReadingCommand(a.Id,
        [
            new(ReadingSource.Plant, a.Plant, Start, 1_000),
            .. sites.Select(site => new ReadingValue(ReadingSource.Site, site, Start, 400)),
        ]), cancel);

        Assert.True(written.Succeeded, written.ToString());
        Assert.Equal(1 + sites.Count, written.Value);
        Assert.Equal(1, lost.Lost);
        Assert.Equal(2, host.TransactionsStarted);
        await using var read = database.NewContext(a.Id);
        var plantVersions = await read.GenerationReadings
            .Where(r => r.PlantId == a.Plant && r.IntervalStartUtc == Start).Select(r => r.Version).ToListAsync(cancel);
        Assert.Equal([1], plantVersions);
        foreach (var site in sites)
        {
            var siteVersions = await read.ConsumptionReadings
                .Where(r => r.SiteId == site && r.IntervalStartUtc == Start).Select(r => r.Version).ToListAsync(cancel);
            Assert.Equal([1], siteVersions);
        }
        var after = await database.TableStatesAsync(cancel);
        Assert.Equal(before["GenerationReadings"].Rows + 1, after["GenerationReadings"].Rows);
        Assert.Equal(before["ConsumptionReadings"].Rows + sites.Count, after["ConsumptionReadings"].Rows);
    }

    /// <summary>
    /// Two commands at one version: just after the command reads the sites' highest versions, another writer saves the
    /// next version of one of its half-hours. The command's insert fails on the unique key (<c>SiteId</c>,
    /// <c>IntervalStartUtc</c>, <c>Version</c>), its transaction rolls back and the exception reaches the caller; the
    /// retrying strategy does not run it again (one transaction), and every table reads as before but for the other
    /// writer's one row.
    /// </summary>
    [Fact]
    public async Task ReadingVersionRaceWritesNothing()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "reading_race", cancel);
        var a = Seeded.Tenant("tenant-a");
        var sites = await SitesAsync(database, a.Id, cancel);
        var race = new ConsumptionReading
        {
            Id = Guid.NewGuid(),
            TenantId = a.Id,
            SiteId = sites[0],
            IntervalStartUtc = Start,
            Version = 1,
            EnergyWh = 999,
        };
        var other = new WritesAfterTheSiteVersionQuery(database, race);
        await using var host = new CommandHost(database, Quick, other);
        var before = await database.TableStatesAsync(cancel);

        var thrown = await Assert.ThrowsAsync<DbUpdateException>(() => host.SendAsync(new ReadingCommand(a.Id,
        [
            new(ReadingSource.Plant, a.Plant, Start, 1_000),
            .. sites.Select(site => new ReadingValue(ReadingSource.Site, site, Start, 400)),
        ]), cancel));

        var cause = Assert.IsType<SqlException>(thrown.InnerException);
        Assert.Contains(cause.Number, new[] { 2601, 2627 });
        Assert.Equal(1, other.Written);
        Assert.Equal(1, host.TransactionsStarted);
        var after = await database.TableStatesAsync(cancel);
        foreach (var table in before.Keys.Where(t => t != "ConsumptionReadings"))
        {
            Assert.Equal((table, before[table]), (table, after[table]));
        }
        Assert.Equal(before["ConsumptionReadings"].Rows + 1, after["ConsumptionReadings"].Rows);
        await using var read = database.NewContext(a.Id);
        var only = Assert.Single(await read.ConsumptionReadings.ToListAsync(cancel));
        Assert.Equal(Columns(race), Columns(only));
    }

    private static async Task<List<Guid>> SitesAsync(TestDatabase database, Guid tenant, CancellationToken cancel)
    {
        await using var context = database.NewContext(tenant);
        return await context.Sites.OrderBy(s => s.Code).Select(s => s.Id).ToListAsync(cancel);
    }

    /// <summary>Tenant A's first site's readings of <see cref="Start"/>, by version.</summary>
    private static async Task<List<ConsumptionReading>> ReadingsAsync(
        TestDatabase database, Seeded.TenantIds tenant, CancellationToken cancel)
    {
        await using var context = database.NewContext(tenant.Id);
        return await context.ConsumptionReadings.AsNoTracking()
            .Where(r => r.SiteId == tenant.Site && r.IntervalStartUtc == Start)
            .OrderBy(r => r.Version).ToListAsync(cancel);
    }

    private static (Guid, Guid, Guid, DateTime, int, long) Columns(ConsumptionReading r) =>
        (r.Id, r.TenantId, r.SiteId, r.IntervalStartUtc, r.Version, r.EnergyWh);

    /// <summary>
    /// The first commit reaches the server, and then its answer is lost: the wake-up error is thrown in its place, so
    /// the caller sees the commit fail although it took effect.
    /// </summary>
    private sealed class LosesTheFirstCommitAnswer : DbTransactionInterceptor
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

    /// <summary>
    /// Another writer: once the command's query of the sites' highest versions has been read and its reader closes,
    /// saves <paramref name="reading"/> from a context of its own, outside the command's transaction, once.
    /// </summary>
    private sealed class WritesAfterTheSiteVersionQuery(TestDatabase database, ConsumptionReading reading) : DbCommandInterceptor
    {
        private int _written;

        public int Written => Volatile.Read(ref _written);

        public override async ValueTask<InterceptionResult> DataReaderClosingAsync(
            DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
        {
            if (command.CommandText.Contains("[ConsumptionReadings]", StringComparison.Ordinal)
                && command.CommandText.Contains("MAX(", StringComparison.Ordinal)
                && Interlocked.CompareExchange(ref _written, 1, 0) == 0)
            {
                await using var context = database.NewContext(reading.TenantId);
                context.ConsumptionReadings.Add(reading);
                await context.SaveChangesAsync(CancellationToken.None);
            }
            return result;
        }
    }
}
