using PpaSettlement.Core;
using PpaSettlement.Core.Energy;

namespace PpaSettlement.Tests.Energy;

/// <summary>
/// SPEC.md sections 9.1 and 9.2 through the half-hour pipeline. Every expected number is a literal read from those
/// sections, where it was computed by hand; none is computed here.
/// </summary>
[Trait("Kind", "anchor")]
public sealed class AnchorTests
{
    private static readonly string[] Sites = ["S01", "S02", "S03"];

    private static SiteConsumption[] Consumption(long s01, long s02, long s03) =>
        [new("S01", s01), new("S02", s02), new("S03", s03)];

    /// <summary>Section 9.1: tenant A, proportional, largest remainder (rules E1, E2, E4, E5).</summary>
    [Fact]
    public void AnchorTenantA()
    {
        var rule = new AllocationRule(Sites, RemainderMode.LargestRemainder, null, null);

        // The table: G = 1,000 Wh; S01, S02, S03 consume 400, 700 and 200 Wh.
        var table = HalfHourPipeline.Allocate(1000, Consumption(400, 700, 200), rule);
        Assert.Equal(new long[] { 308, 538, 154 }, table.Sites.Select(s => s.UncappedWh));
        Assert.Equal(new long[] { 308, 538, 154 }, table.Sites.Select(s => s.PpaWh));
        Assert.Equal(new long[] { 92, 162, 46 }, table.Sites.Select(s => s.TopUpWh));
        Assert.Equal(0, table.SurplusWh);

        // The tie: G = 1,000 Wh and three sites of 500 Wh; the lowest code takes the leftover Wh. SPEC gives a'_i and
        // a_i (334, 333, 333); it leaves t_i and S unstated, so they are not asserted.
        var tie = HalfHourPipeline.Allocate(1000, Consumption(500, 500, 500), rule);
        Assert.Equal(new long[] { 334, 333, 333 }, tie.Sites.Select(s => s.UncappedWh));
        Assert.Equal(new long[] { 334, 333, 333 }, tie.Sites.Select(s => s.PpaWh));

        // The surplus: G = 1,500 Wh, the table's consumption. SPEC gives a'_i, a_i and S; it leaves t_i unstated, so
        // it is not asserted.
        var surplus = HalfHourPipeline.Allocate(1500, Consumption(400, 700, 200), rule);
        Assert.Equal(new long[] { 461, 808, 231 }, surplus.Sites.Select(s => s.UncappedWh));
        Assert.Equal(new long[] { 400, 700, 200 }, surplus.Sites.Select(s => s.PpaWh));
        Assert.Equal(200, surplus.SurplusWh);
    }

    /// <summary>
    /// Section 9.2: tenant B, fixed ratios 0.50, 0.30, 0.20, designated site S01 (rules E1, E3, E4, E5, E6). G = 1,001
    /// Wh; S01, S02, S03 consume 600, 250 and 400 Wh. SPEC states every value asserted here.
    /// </summary>
    [Fact]
    public void AnchorTenantB()
    {
        var ratios = new Dictionary<string, decimal> { ["S01"] = 0.50m, ["S02"] = 0.30m, ["S03"] = 0.20m };
        var rule = new AllocationRule(Sites, RemainderMode.DesignatedSite, "S01", ratios);

        var result = HalfHourPipeline.Allocate(1001, Consumption(600, 250, 400), rule);

        Assert.Equal(new[] { "S01", "S02", "S03" }, result.Sites.Select(s => s.SiteCode));
        Assert.Equal(new long[] { 501, 300, 200 }, result.Sites.Select(s => s.UncappedWh));
        Assert.Equal(new long[] { 501, 250, 200 }, result.Sites.Select(s => s.PpaWh));
        Assert.Equal(new long[] { 99, 0, 200 }, result.Sites.Select(s => s.TopUpWh));
        Assert.Equal(50, result.SurplusWh);
    }
}
