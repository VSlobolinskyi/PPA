using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core;
using PpaSettlement.Data.Resilience;
using PpaSettlement.Data.Seeding;
using PpaSettlement.IntegrationTests.Commands;
using PpaSettlement.IntegrationTests.Fixtures;

namespace PpaSettlement.IntegrationTests.Seed;

[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class ScenarioTests(SqlServerFixture sql)
{
    /// <summary>
    /// SPEC.md section 2, "A scenario": on a database holding the seed's whole chain, the loader with tenant A, tenant
    /// B's configuration and the name <c>t3</c> writes, under tenant A, one customer, one plant, one contract, three
    /// sites and three fixed ratios, every code starting <c>t3-</c>, with tenant B's prices, tax rate, remainder mode
    /// and ratios and the designated site the copy of tenant B's; then the chain's two runs, two invoices and two
    /// approvals for that customer. No row of tenant B changes. Without the prefix the customer's code would collide
    /// with tenant A's own <c>C01</c>, and the load would fail.
    /// </summary>
    [Fact]
    public async Task ScenarioCodesArePrefixed()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.ChainSeededAsync(sql, "scenario", cancel);
        var tenantA = Seeded.Tenant("tenant-a");
        var tenantB = Seeded.Tenant("tenant-b");
        var seeded = ReferenceDataSeed.Build();
        var contractB = seeded.Contracts.Single(c => c.CustomerId == tenantB.Customer);
        var ratiosB = seeded.Sites.Where(s => s.ContractId == contractB.Id)
            .Join(seeded.FixedRatios, s => s.Id, r => r.SiteId, (s, r) => (s.Code, r.BillingMonth, r.Ratio))
            .OrderBy(r => r.Code, StringComparer.Ordinal)
            .ToList();
        var designatedB = seeded.Sites.Single(s => s.Id == contractB.RemainderSiteId).Code;
        var beforeB = await database.TenantTableStatesAsync(tenantB.Id, cancel);

        await using (var host = new CommandHost(database, RetryPolicy.Seed))
        {
            await ScenarioLoader.LoadAsync(host.Scopes, tenantA.Id, tenantB.Key, "t3", cancel);
        }

        await using var read = database.NewContext(tenantA.Id);
        Assert.Equal(["C01", "t3-C01"], Codes(await read.Customers.Select(c => c.Code).ToListAsync(cancel)));
        Assert.Equal(["P01", "t3-P01"], Codes(await read.Plants.Select(p => p.Code).ToListAsync(cancel)));
        var customer = await read.Customers.SingleAsync(c => c.Code == "t3-C01", cancel);
        var plant = await read.Plants.SingleAsync(p => p.Code == "t3-P01", cancel);

        var contracts = await read.Contracts.ToListAsync(cancel);
        Assert.Equal(2, contracts.Count);
        var contract = Assert.Single(contracts, c => c.CustomerId == customer.Id);
        Assert.Equal(plant.Id, contract.PlantId);
        Assert.Equal(
            (contractB.PpaUnitPriceYenPerKwh, contractB.TopUpUnitPriceYenPerKwh, contractB.TaxRatePercent, contractB.RemainderMode),
            (contract.PpaUnitPriceYenPerKwh, contract.TopUpUnitPriceYenPerKwh, contract.TaxRatePercent, contract.RemainderMode));
        Assert.Equal(RemainderMode.DesignatedSite, contract.RemainderMode);

        var sites = await read.Sites.Where(s => s.ContractId == contract.Id).ToListAsync(cancel);
        Assert.Equal(["t3-S01", "t3-S02", "t3-S03"], Codes(sites.Select(s => s.Code)));
        Assert.Equal(6, await read.Sites.CountAsync(cancel));
        Assert.Equal($"t3-{designatedB}", sites.Single(s => s.Id == contract.RemainderSiteId).Code);

        var codeOf = sites.ToDictionary(s => s.Id, s => s.Code);
        var ratios = await read.FixedRatios.ToListAsync(cancel);
        Assert.Equal(3, ratios.Count);
        Assert.Equal(ratiosB.Select(r => ($"t3-{r.Code}", r.BillingMonth, r.Ratio)),
            ratios.Select(r => (codeOf[r.SiteId], r.BillingMonth, r.Ratio)).OrderBy(r => r.Item1, StringComparer.Ordinal));

        var runs = await read.SettlementRuns.Where(r => r.CustomerId == customer.Id).ToListAsync(cancel);
        Assert.Equal(2, runs.Count);
        var invoices = await read.Invoices.Where(i => i.CustomerId == customer.Id).ToListAsync(cancel);
        Assert.Equal(2, invoices.Count);
        Assert.Equal(runs.Select(r => r.Id).Order(), invoices.Select(i => i.SettlementRunId).Order());
        var invoiceIds = invoices.Select(i => i.Id).ToList();
        Assert.Equal(2, await read.Approvals.CountAsync(a => invoiceIds.Contains(a.InvoiceId), cancel));

        Assert.Equal(beforeB, await database.TenantTableStatesAsync(tenantB.Id, cancel));
    }

    private static List<string> Codes(IEnumerable<string> codes) => codes.Order(StringComparer.Ordinal).ToList();
}
