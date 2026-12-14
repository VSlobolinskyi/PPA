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
}
