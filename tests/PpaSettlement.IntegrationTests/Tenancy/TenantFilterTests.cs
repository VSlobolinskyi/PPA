using Microsoft.EntityFrameworkCore;
using PpaSettlement.Data.Entities;
using PpaSettlement.IntegrationTests.Fixtures;

namespace PpaSettlement.IntegrationTests.Tenancy;

[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class TenantFilterTests(SqlServerFixture sql)
{
    /// <summary>
    /// Rule T1's mechanism on SQL Server: with two tenants' customers written directly, a context whose
    /// <c>CurrentTenantId</c> is tenant A's reads only A's, one with tenant B's only B's, and one with no tenant set
    /// reads none.
    /// </summary>
    [Fact]
    public async Task QueryFilterScopesToCurrentTenant()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.MigratedAsync(sql, "filter", cancel);
        var tenantA = new Tenant { Id = Guid.NewGuid(), Key = "filter-a", LegalName = "Filter Test Retail A", RegistrationNumber = "T0000000000001" };
        var tenantB = new Tenant { Id = Guid.NewGuid(), Key = "filter-b", LegalName = "Filter Test Retail B", RegistrationNumber = "T0000000000002" };
        Customer[] customersA =
        [
            new() { Id = Guid.NewGuid(), TenantId = tenantA.Id, Code = "filter-C01", Name = "Buyer A1" },
            new() { Id = Guid.NewGuid(), TenantId = tenantA.Id, Code = "filter-C02", Name = "Buyer A2" },
        ];
        Customer[] customersB = [new() { Id = Guid.NewGuid(), TenantId = tenantB.Id, Code = "filter-C01", Name = "Buyer B1" }];
        await using (var context = database.NewContext())
        {
            context.Tenants.AddRange(tenantA, tenantB);
            context.Customers.AddRange(customersA);
            context.Customers.AddRange(customersB);
            await context.SaveChangesAsync(cancel);
        }

        Assert.Equal(Ids(customersA), await ReadIdsAsync(database, tenantA.Id, cancel));
        Assert.Equal(Ids(customersB), await ReadIdsAsync(database, tenantB.Id, cancel));
        Assert.Empty(await ReadIdsAsync(database, null, cancel));
    }

    private static List<Guid> Ids(IEnumerable<Customer> customers) => customers.Select(c => c.Id).Order().ToList();

    private static async Task<List<Guid>> ReadIdsAsync(TestDatabase database, Guid? tenant, CancellationToken cancel)
    {
        await using var context = database.NewContext(tenant);
        var ids = await context.Customers.Select(c => c.Id).ToListAsync(cancel);
        return ids.Order().ToList();
    }
}
