using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Api.Features.Runs;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.Data.Commands;
using PpaSettlement.IntegrationTests.Commands;
using PpaSettlement.IntegrationTests.Fixtures;
using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests.Api;

/// <summary>
/// <c>GET /t/{key}/runs/{id}</c> on a database where each tenant's November is settled (SPEC.md section 2, the public
/// deployment; rules T1, T2): a run's month totals per site match its own allocation rows, another tenant's run is
/// missing as an unknown id is, and an id that is not a GUID is refused.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class RunsRouteTests(SqlServerFixture sql, SettledRuns runs) : IClassFixture<SettledRuns>
{
    /// <summary>The properties a run's answer has, in the order the API writes them.</summary>
    private static readonly string[] RunProperties =
        ["id", "customerId", "billingMonth", "createdAtUtc", "generationWh", "surplusWh", "sites"];

    private static readonly string[] SiteProperties = ["code", "consumptionWh", "ppaWh", "topUpWh"];

    /// <summary>
    /// Each tenant's run on its own route answers 200 with the run's row (its id, customer, month, time made,
    /// generation and surplus), and each site's consumption, PPA and top-up equal to the sums this test reads itself
    /// from the run's <c>Allocation</c> rows, sites ordered by code, though the tenant's month has a second run. The
    /// surplus is the generation less the PPA of every site (rule E6).
    /// </summary>
    [Fact]
    public async Task RunRouteAnswersMonthTotals()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(runs.Database.ConnectionString);
        using var client = host.CreateClient();

        foreach (var (tenant, runId) in runs.Each)
        {
            List<RunSiteTotals> expectedSites;
            RunItem expected;
            await using (var read = runs.Database.NewContext(tenant.Id))
            {
                var row = await read.SettlementRuns.SingleAsync(r => r.Id == runId, cancel);
                var codes = await read.Sites.ToDictionaryAsync(s => s.Id, s => s.Code, cancel);
                var allocations = await read.Allocations.Where(a => a.SettlementRunId == runId).ToListAsync(cancel);
                expectedSites = allocations
                    .GroupBy(a => codes[a.SiteId])
                    .OrderBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => new RunSiteTotals(g.Key, g.Sum(a => a.ConsumptionWh), g.Sum(a => a.PpaWh), g.Sum(a => a.TopUpWh)))
                    .ToList();
                expected = new RunItem(row.Id, row.CustomerId, "2026-11", row.CreatedAtUtc, row.GenerationWh, row.SurplusWh, expectedSites);
                Assert.Equal((tenant.Customer, MonthOfReadings.November.FirstDay), (row.CustomerId, row.BillingMonth));
                // The tenant's month has a second run, so totals summed across runs would not match.
                Assert.Equal(2, await read.SettlementRuns.CountAsync(cancel));
            }
            Assert.Equal(["S01", "S02", "S03"], expectedSites.Select(s => s.Code));

            using var response = await client.GetAsync($"/t/{tenant.Key}/runs/{runId}", cancel);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using (var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel)))
            {
                Assert.Equal(RunProperties, body.RootElement.EnumerateObject().Select(p => p.Name));
                Assert.All(body.RootElement.GetProperty("sites").EnumerateArray(),
                    site => Assert.Equal(SiteProperties, site.EnumerateObject().Select(p => p.Name)));
            }
            var answered = await response.Content.ReadFromJsonAsync<RunItem>(cancel);
            Assert.NotNull(answered);
            Assert.Equal(
                (expected.Id, expected.CustomerId, expected.BillingMonth, expected.CreatedAtUtc, expected.GenerationWh, expected.SurplusWh),
                (answered.Id, answered.CustomerId, answered.BillingMonth, answered.CreatedAtUtc, answered.GenerationWh, answered.SurplusWh));
            Assert.Equal(expectedSites, answered.Sites);
            Assert.Equal(answered.GenerationWh - expectedSites.Sum(s => s.PpaWh), answered.SurplusWh);
        }
    }

    /// <summary>
    /// Rule T2: tenant B's run, which tenant B's route answers, is missing on tenant A's route, with the body an id no
    /// record has gets: the same status, type, title and detail, every byte equal but the id and the trace id.
    /// </summary>
    [Fact]
    public async Task RunOfAnotherTenantIsNotFound()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(runs.Database.ConnectionString);
        using var client = host.CreateClient();
        var runB = runs.Each.Single(r => r.Tenant.Key == "tenant-b").Run;
        using (var own = await client.GetAsync($"/t/tenant-b/runs/{runB}", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        }

        using var other = await client.GetAsync($"/t/tenant-a/runs/{runB}", cancel);
        var otherBody = await MissingRecordProblem.AssertAsync(other, $"No SettlementRun has the id {runB}.", cancel);

        var unknownId = Guid.NewGuid();
        using var unknown = await client.GetAsync($"/t/tenant-a/runs/{unknownId}", cancel);
        var unknownBody = await MissingRecordProblem.AssertAsync(unknown, $"No SettlementRun has the id {unknownId}.", cancel);
        Assert.Equal(
            MissingRecordProblem.Comparable(unknownBody, unknownId.ToString()),
            MissingRecordProblem.Comparable(otherBody, runB.ToString()));
    }

    /// <summary>
    /// An id no run has answers 404 with the missing-record body, naming the id, on the database where the route's
    /// tenant has runs: so the 404 comes from the id, not from an empty table.
    /// </summary>
    [Fact]
    public async Task UnknownRunIsNotFound()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(runs.Database.ConnectionString);
        using var client = host.CreateClient();
        var id = Guid.NewGuid();

        using var response = await client.GetAsync($"/t/tenant-a/runs/{id}", cancel);

        await MissingRecordProblem.AssertAsync(response, $"No SettlementRun has the id {id}.", cancel);
    }

    /// <summary>
    /// The id is the route's only: an <c>id</c> in the query string, and an <c>id</c> in a JSON body, each naming
    /// tenant A's run beside an id in the path no run has, answer the path id's 404, not the run.
    /// </summary>
    [Fact]
    public async Task RunIdIsReadFromTheRouteOnly()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(runs.Database.ConnectionString);
        using var client = host.CreateClient();
        var runA = runs.Each.Single(r => r.Tenant.Key == "tenant-a").Run;
        var unknownId = Guid.NewGuid();

        using (var query = await client.GetAsync($"/t/tenant-a/runs/{unknownId}?id={runA}", cancel))
        {
            await MissingRecordProblem.AssertAsync(query, $"No SettlementRun has the id {unknownId}.", cancel);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, $"/t/tenant-a/runs/{unknownId}")
        {
            Content = new StringContent($$"""{"id":"{{runA}}"}""", System.Text.Encoding.UTF8, "application/json"),
        };
        using var body = await client.SendAsync(request, cancel);
        await MissingRecordProblem.AssertAsync(body, $"No SettlementRun has the id {unknownId}.", cancel);
    }

    /// <summary>An id that is not a GUID fails to bind and answers the pipeline's 400, naming the id.</summary>
    [Fact]
    public async Task RunRouteRefusesMalformedId()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(sql.Seeded.ConnectionString);
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/t/tenant-a/runs/not-a-guid", cancel);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        Assert.Equal(400, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(ProblemResponses.BadRequestType, body.RootElement.GetProperty("type").GetString());
        Assert.Contains(body.RootElement.GetProperty("errors").EnumerateObject(),
            e => string.Equals(e.Name, "id", StringComparison.OrdinalIgnoreCase));
        Assert.False(string.IsNullOrEmpty(body.RootElement.GetProperty("traceId").GetString()));
    }
}

/// <summary>
/// A seeded database of its own where each tenant's November is written through the reading command and settled
/// twice through the settlement command, once for the tests of <see cref="RunsRouteTests"/>: tenant A on section 9.1's
/// values, tenant B on section 9.2's. The tests ask for each tenant's first run; the second is there so a total summed
/// across runs is wrong. Dropped after the class's last test.
/// </summary>
public sealed class SettledRuns(SqlServerFixture sql) : IAsyncLifetime
{
    /// <summary>The database. Its connection string holds the password: never print it.</summary>
    public TestDatabase Database { get; private set; } = null!;

    /// <summary>Each tenant with its first settled run's id.</summary>
    public IReadOnlyList<(Seeded.TenantIds Tenant, Guid Run)> Each { get; private set; } = [];

    public async ValueTask InitializeAsync()
    {
        var cancel = TestContext.Current.CancellationToken;
        Database = await TestDatabase.SeededAsync(sql, "runs_route", cancel);
        try
        {
            await using var host = new CommandHost(Database);
            var settled = new List<(Seeded.TenantIds, Guid)>();
            foreach (var (key, plantWh, siteWh) in new[] { ("tenant-a", 1_000L, new long[] { 400, 700, 200 }), ("tenant-b", 1_001L, [600, 250, 400]) })
            {
                var tenant = Seeded.Tenant(key);
                var sites = await MonthOfReadings.SitesAsync(Database, tenant.Id, cancel);
                await MonthOfReadings.WriteMonthAsync(host, tenant, sites, plantWh, siteWh, cancel);
                var run = await host.SendAsync(new SettlementCommand(tenant.Id, tenant.Customer, MonthOfReadings.November.FirstDay), cancel);
                Assert.True(run.Succeeded, run.ToString());
                // The month settled again, on the same readings, into a second run the tests never ask for: a total
                // summed across the tenant's runs, not the one asked for, comes out doubled.
                var again = await host.SendAsync(new SettlementCommand(tenant.Id, tenant.Customer, MonthOfReadings.November.FirstDay), cancel);
                Assert.True(again.Succeeded, again.ToString());
                Assert.NotEqual(run.Value, again.Value);
                settled.Add((tenant, run.Value));
            }
            Each = settled;
        }
        catch
        {
            await Database.DisposeAsync();
            Database = null!;
            throw;
        }
    }

    // No database to drop when the setup failed: SeededAsync drops its own on a failed seed, and InitializeAsync drops
    // it and clears the property on a failed settlement.
    public ValueTask DisposeAsync() => Database is { } database ? database.DisposeAsync() : default;
}
