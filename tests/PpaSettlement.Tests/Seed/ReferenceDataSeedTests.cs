using System.Text.RegularExpressions;
using PpaSettlement.Core;
using PpaSettlement.Data.Seeding;

namespace PpaSettlement.Tests.Seed;

[Trait("Kind", "unit")]
public sealed partial class ReferenceDataSeedTests
{
    /// <summary>
    /// Rule I7: the seed's registration numbers are <c>T0000000000001</c> and <c>T0000000000002</c>, each <c>T</c>
    /// and 13 digits, the first of them 0, which no corporation's number has.
    /// </summary>
    [Fact]
    public void SeedRegistrationNumbersAreSynthetic()
    {
        var numbers = ReferenceDataSeed.Build().Tenants.Select(t => t.RegistrationNumber).ToList();

        Assert.Equal(["T0000000000001", "T0000000000002"], numbers.Order(StringComparer.Ordinal));
        Assert.All(numbers, n => Assert.Matches(SyntheticNumber(), n));
    }

    /// <summary>
    /// Rule T3: tenant A's contract has no fixed ratio and <c>LargestRemainder</c>, with no designated site; tenant
    /// B's has a fixed ratio for each of its three sites in 2026-11, 0.50, 0.30 and 0.20, summing to exactly 1, and
    /// <c>DesignatedSite</c> on S01 (SPEC.md sections 9.1 and 9.2).
    /// </summary>
    [Fact]
    public void SeedFollowsEachTenantsConfiguration()
    {
        var data = ReferenceDataSeed.Build();
        var a = data.Tenants.Single(t => t.Key == "tenant-a");
        var b = data.Tenants.Single(t => t.Key == "tenant-b");

        var contractA = Assert.Single(data.Contracts, c => c.TenantId == a.Id);
        Assert.Equal(RemainderMode.LargestRemainder, contractA.RemainderMode);
        Assert.Null(contractA.RemainderSiteId);
        Assert.Equal(["S01", "S02", "S03"], data.Sites.Where(s => s.ContractId == contractA.Id).Select(s => s.Code).Order());
        Assert.DoesNotContain(data.FixedRatios, r => r.TenantId == a.Id);

        var contractB = Assert.Single(data.Contracts, c => c.TenantId == b.Id);
        var sitesB = data.Sites.Where(s => s.ContractId == contractB.Id).ToDictionary(s => s.Code);
        Assert.Equal(["S01", "S02", "S03"], sitesB.Keys.Order());
        Assert.Equal(RemainderMode.DesignatedSite, contractB.RemainderMode);
        Assert.Equal(sitesB["S01"].Id, contractB.RemainderSiteId);

        var ratiosB = data.FixedRatios.Where(r => r.TenantId == b.Id).ToList();
        Assert.All(ratiosB, r => Assert.Equal(new DateOnly(2026, 11, 1), r.BillingMonth));
        Assert.Equal(
            new Dictionary<string, decimal> { ["S01"] = 0.50m, ["S02"] = 0.30m, ["S03"] = 0.20m },
            ratiosB.ToDictionary(r => sitesB.Values.Single(s => s.Id == r.SiteId).Code, r => r.Ratio));
        Assert.Equal(1m, ratiosB.Sum(r => r.Ratio));
    }

    [GeneratedRegex("^T0[0-9]{12}$")]
    private static partial Regex SyntheticNumber();
}
