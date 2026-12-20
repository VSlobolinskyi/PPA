using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core;
using PpaSettlement.Data;
using PpaSettlement.Data.Entities;
using PpaSettlement.IntegrationTests.Fixtures;

namespace PpaSettlement.IntegrationTests.Data;

[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class ContractTests(SqlServerFixture sql)
{
    /// <summary>
    /// SPEC.md section 2: a contract's <c>RemainderSiteId</c> is set exactly when its mode is <c>DesignatedSite</c>.
    /// The database refuses a designated-site contract with no site and a largest-remainder contract with one of its
    /// own sites, and takes a designated-site contract with its site.
    /// </summary>
    [Fact]
    public async Task RemainderSiteSetExactlyWhenDesignated()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.MigratedAsync(sql, "contract", cancel);
        var tenant = new Tenant { Id = Guid.NewGuid(), Key = "tenant-c", LegalName = "Contract Test Retail", RegistrationNumber = "T0000000000001" };
        var customers = Enumerable.Range(1, 3)
            .Select(i => new Customer { Id = Guid.NewGuid(), TenantId = tenant.Id, Code = $"contract-C0{i}", Name = $"Buyer {i}" })
            .ToArray();
        var plant = new Plant { Id = Guid.NewGuid(), TenantId = tenant.Id, Code = "contract-P01" };
        var contract = NewContract(tenant, customers[0], plant, RemainderMode.LargestRemainder, null);
        var site = new Site { Id = Guid.NewGuid(), TenantId = tenant.Id, ContractId = contract.Id, Code = "S01", Name = "Site 1" };
        await using (var context = database.NewContext())
        {
            context.Tenants.Add(tenant);
            context.Customers.AddRange(customers);
            context.Plants.Add(plant);
            context.Contracts.Add(contract);
            context.Sites.Add(site);
            await context.SaveChangesAsync(cancel);
        }

        await AssertRefusedAsync(database, context =>
        {
            context.Contracts.Add(NewContract(tenant, customers[1], plant, RemainderMode.DesignatedSite, null));
            return Task.CompletedTask;
        }, cancel);
        // The largest-remainder contract with a site is the stored contract given its own site, so only the check
        // constraint is broken: a new contract naming a site would name another contract's site, which the foreign key
        // to the contract's own sites refuses too.
        await AssertRefusedAsync(database, async context =>
        {
            var stored = await context.Contracts.SingleAsync(c => c.Id == contract.Id, cancel);
            stored.RemainderSiteId = site.Id;
        }, cancel, tenant.Id);

        await using (var context = database.NewContext(tenant.Id))
        {
            var stored = await context.Contracts.SingleAsync(c => c.Id == contract.Id, cancel);
            stored.RemainderMode = RemainderMode.DesignatedSite;
            stored.RemainderSiteId = site.Id;
            await context.SaveChangesAsync(cancel);
        }

        await using var read = database.NewContext(tenant.Id);
        var contracts = await read.Contracts.ToListAsync(cancel);
        var only = Assert.Single(contracts);
        Assert.Equal((RemainderMode.DesignatedSite, site.Id), (only.RemainderMode, only.RemainderSiteId));
    }

    private static Contract NewContract(Tenant tenant, Customer customer, Plant plant, RemainderMode mode, Guid? site) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = tenant.Id,
        CustomerId = customer.Id,
        PlantId = plant.Id,
        PpaUnitPriceYenPerKwh = 18.40m,
        TopUpUnitPriceYenPerKwh = 24.85m,
        TaxRatePercent = 10,
        RemainderMode = mode,
        RemainderSiteId = site,
    };

    private static async Task AssertRefusedAsync(
        TestDatabase database, Func<SettlementDbContext, Task> write, CancellationToken cancel, Guid? tenant = null)
    {
        await using var context = database.NewContext(tenant);
        await write(context);

        var refused = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancel));

        var sqlError = Assert.IsType<SqlException>(refused.InnerException);
        Assert.Contains("CK_Contracts_RemainderSite", sqlError.Message, StringComparison.Ordinal);
    }
}
