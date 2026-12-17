using PpaSettlement.Core;
using PpaSettlement.Core.Energy;

namespace PpaSettlement.Tests.Energy;

/// <summary>
/// Rule E3's refusals, and the other configurations and inputs SPEC.md sections 2 and 4 do not allow. A refused rule
/// throws from its constructor, so no rule exists and no allocation is answered.
/// </summary>
[Trait("Kind", "unit")]
public sealed class AllocationUnitTests
{
    private static readonly string[] Sites = ["S01", "S02", "S03"];

    private static AllocationRule Fixed(params decimal[] ratios) => new(Sites, RemainderMode.DesignatedSite, "S01",
        Sites.Zip(ratios).ToDictionary(p => p.First, p => p.Second));

    /// <summary>E3: ratios summing to 0.999999 or 1.000001 are refused, the reason naming each ratio and the sum.</summary>
    [Fact]
    public void RatiosNotSummingToOneRefused()
    {
        var under = Assert.Throws<InvalidAllocationRuleException>(() => Fixed(0.5m, 0.3m, 0.199999m));
        Assert.Contains("do not sum to exactly 1", under.Message);
        Assert.Contains("S01 0.5, S02 0.3, S03 0.199999 (sum 0.999999)", under.Message);

        var over = Assert.Throws<InvalidAllocationRuleException>(() => Fixed(0.5m, 0.3m, 0.200001m));
        Assert.Contains("do not sum to exactly 1", over.Message);
        Assert.Contains("S01 0.5, S02 0.3, S03 0.200001 (sum 1.000001)", over.Message);

        Assert.Equal(1m, Fixed(0.5m, 0.3m, 0.2m).FixedRatios!.Values.Sum());
    }

    /// <summary>E3: ratios for some sites only are refused, the reason naming the site without one and the ratios.</summary>
    [Fact]
    public void PartialFixedRatiosRefused()
    {
        var ratios = new Dictionary<string, decimal> { ["S01"] = 0.6m, ["S02"] = 0.4m };

        var refused = Assert.Throws<InvalidAllocationRuleException>(
            () => new AllocationRule(Sites, RemainderMode.LargestRemainder, null, ratios));

        Assert.Contains("site S03 has none", refused.Message);
        Assert.Contains("S01 0.6, S02 0.4, S03 none (sum 1.0)", refused.Message);
        Assert.Null(new AllocationRule(Sites, RemainderMode.LargestRemainder, null, null).FixedRatios);
        Assert.Null(new AllocationRule(Sites, RemainderMode.LargestRemainder, null, new Dictionary<string, decimal>())
            .FixedRatios);
    }

    /// <summary>
    /// Section 2: a ratio is "between 0 and 1 inclusive" and stored as <c>decimal(7,6)</c>; the designated site is
    /// "set exactly when the mode is <c>DesignatedSite</c>" and is one of the contract's sites; site codes are unique.
    /// </summary>
    [Fact]
    public void RuleOutsideTheRecordsRefused()
    {
        Assert.Contains("S01's ratio is not between 0 and 1",
            Assert.Throws<InvalidAllocationRuleException>(() => Fixed(1.5m, -0.5m, 0m)).Message);
        Assert.Contains("S02's ratio is not between 0 and 1",
            Assert.Throws<InvalidAllocationRuleException>(() => Fixed(0.5m, -0.5m, 1m)).Message);
        Assert.Contains("S02's ratio has more than six decimals",
            Assert.Throws<InvalidAllocationRuleException>(() => Fixed(0.5m, 0.4999995m, 0.0000005m)).Message);
        // Trailing zeros are not decimals: 0.5000000 is 0.5.
        Assert.Equal(0.5m, Fixed(0.5000000m, 0.3m, 0.2m).FixedRatios!["S01"]);
        var unknown = new Dictionary<string, decimal> { ["S01"] = 0.5m, ["S02"] = 0.3m, ["S03"] = 0.2m, ["S04"] = 0m };
        Assert.Contains("S04 is not one of the contract's sites", Assert.Throws<InvalidAllocationRuleException>(
            () => new AllocationRule(Sites, RemainderMode.LargestRemainder, null, unknown)).Message);

        Assert.Throws<InvalidAllocationRuleException>(
            () => new AllocationRule(Sites, RemainderMode.LargestRemainder, "S01", null));
        Assert.Throws<InvalidAllocationRuleException>(
            () => new AllocationRule(Sites, RemainderMode.DesignatedSite, null, null));
        Assert.Throws<InvalidAllocationRuleException>(
            () => new AllocationRule(Sites, RemainderMode.DesignatedSite, "S09", null));
        Assert.Throws<InvalidAllocationRuleException>(
            () => new AllocationRule(Sites, (RemainderMode)2, null, null));
        Assert.Throws<InvalidAllocationRuleException>(
            () => new AllocationRule([], RemainderMode.LargestRemainder, null, null));
        Assert.Throws<InvalidAllocationRuleException>(
            () => new AllocationRule(["S01", "S01"], RemainderMode.LargestRemainder, null, null));
        Assert.Throws<InvalidAllocationRuleException>(
            () => new AllocationRule(["S01", ""], RemainderMode.LargestRemainder, null, null));
    }

    /// <summary>
    /// The pipeline's guards on its caller: G and each consumption 0 or more; each of the contract's sites given
    /// exactly once, and no other; a total consumption that fits a long. Each is a plain argument error.
    /// </summary>
    [Fact]
    public void HalfHourInputRefused()
    {
        var rule = new AllocationRule(Sites, RemainderMode.LargestRemainder, null, null);
        SiteConsumption[] all = [new("S01", 1), new("S02", 2), new("S03", 3)];

        Assert.Throws<ArgumentOutOfRangeException>(() => HalfHourPipeline.Allocate(-1, all, rule));
        AssertRefused("S02's consumption is below 0", [new("S01", 1), new("S02", -2), new("S03", 3)]);
        AssertRefused("Site S03 has no consumption", [new("S01", 1), new("S02", 2)]);
        AssertRefused("Site S02 is given twice", [new("S01", 1), new("S02", 2), new("S02", 2), new("S03", 3)]);
        AssertRefused("Site S04 is not one of the contract's sites", [.. all, new("S04", 1)]);
        AssertRefused("sums beyond", [new("S01", long.MaxValue), new("S02", 1), new("S03", 0)]);
        Assert.Equal(6, HalfHourPipeline.Allocate(6, all, rule).Sites.Sum(s => s.PpaWh));

        void AssertRefused(string reason, SiteConsumption[] consumption)
        {
            var refused = Assert.Throws<ArgumentException>(() => HalfHourPipeline.Allocate(6, consumption, rule));
            Assert.IsNotType<InvalidAllocationRuleException>(refused);
            Assert.Contains(reason, refused.Message);
        }
    }
}
