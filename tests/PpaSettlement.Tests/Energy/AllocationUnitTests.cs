using System.Globalization;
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
        Assert.Contains("S01 0.500000, S02 0.300000, S03 0.199999 (sum 0.999999)", under.Message);

        var over = Assert.Throws<InvalidAllocationRuleException>(() => Fixed(0.5m, 0.3m, 0.200001m));
        Assert.Contains("do not sum to exactly 1", over.Message);
        Assert.Contains("S01 0.500000, S02 0.300000, S03 0.200001 (sum 1.000001)", over.Message);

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
        Assert.Contains("S01 0.600000, S02 0.400000, S03 none (sum 1.000000)", refused.Message);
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
        // Trailing zeros are not decimals: 0.5000000 is accepted, and every ratio is kept with six decimals.
        var normalised = Fixed(0.5000000m, 0.3m, 0.2m).FixedRatios!;
        Assert.Equal("0.500000", normalised["S01"].ToString(CultureInfo.InvariantCulture));
        Assert.Equal("0.300000", normalised["S02"].ToString(CultureInfo.InvariantCulture));
        Assert.Equal("0.200000", normalised["S03"].ToString(CultureInfo.InvariantCulture));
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
    /// A refusal names its kind, so a caller tells rule E3's from the others without reading a message or a parameter
    /// name: each ratio refusal (some sites only, a code not the contract's, a ratio outside 0 to 1 or with more than
    /// six decimals, a sum other than 1) is <see cref="AllocationRuleRefusal.FixedRatios"/>; no site, a site with no
    /// code or a repeated code is <see cref="AllocationRuleRefusal.Sites"/>; a designated site that does not fit the
    /// mode, or an unknown mode, is <see cref="AllocationRuleRefusal.Remainder"/>. Each reason is the message without
    /// the parameter's name.
    /// </summary>
    [Fact]
    public void RatioRefusalsAreTheirOwnKind()
    {
        var cases = new (string Case, Func<AllocationRule> Build, AllocationRuleRefusal Kind)[]
        {
            ("some sites only", () => new AllocationRule(Sites, RemainderMode.LargestRemainder, null,
                new Dictionary<string, decimal> { ["S01"] = 0.6m, ["S02"] = 0.4m }), AllocationRuleRefusal.FixedRatios),
            ("a code not the contract's", () => new AllocationRule(Sites, RemainderMode.LargestRemainder, null,
                new Dictionary<string, decimal> { ["S01"] = 0.5m, ["S02"] = 0.3m, ["S03"] = 0.2m, ["S04"] = 0m }),
                AllocationRuleRefusal.FixedRatios),
            ("a ratio below 0", () => Fixed(0.5m, -0.5m, 1m), AllocationRuleRefusal.FixedRatios),
            ("a ratio above 1", () => Fixed(1.5m, -0.5m, 0m), AllocationRuleRefusal.FixedRatios),
            ("a ratio with seven decimals", () => Fixed(0.5m, 0.4999995m, 0.0000005m), AllocationRuleRefusal.FixedRatios),
            ("a sum other than 1", () => Fixed(0.5m, 0.3m, 0.199999m), AllocationRuleRefusal.FixedRatios),
            ("no site", () => new AllocationRule([], RemainderMode.LargestRemainder, null, null), AllocationRuleRefusal.Sites),
            ("a site with no code", () => new AllocationRule(["S01", ""], RemainderMode.LargestRemainder, null, null),
                AllocationRuleRefusal.Sites),
            ("a repeated code", () => new AllocationRule(["S01", "S01"], RemainderMode.LargestRemainder, null, null),
                AllocationRuleRefusal.Sites),
            ("a designated site under LargestRemainder", () => new AllocationRule(Sites, RemainderMode.LargestRemainder, "S01", null),
                AllocationRuleRefusal.Remainder),
            ("DesignatedSite with none", () => new AllocationRule(Sites, RemainderMode.DesignatedSite, null, null),
                AllocationRuleRefusal.Remainder),
            ("a designated site not the contract's", () => new AllocationRule(Sites, RemainderMode.DesignatedSite, "S09", null),
                AllocationRuleRefusal.Remainder),
            ("an unknown mode", () => new AllocationRule(Sites, (RemainderMode)2, null, null), AllocationRuleRefusal.Remainder),
        };

        var wrong = new List<string>();
        foreach (var (name, build, kind) in cases)
        {
            var refused = Assert.Throws<InvalidAllocationRuleException>(() => build());
            if (refused.Kind != kind)
            {
                wrong.Add($"{name}: expected {kind}, got {refused.Kind}");
            }
            if (refused.Reason.Contains("(Parameter", StringComparison.Ordinal) || !refused.Message.StartsWith(refused.Reason, StringComparison.Ordinal))
            {
                wrong.Add($"{name}: the reason \"{refused.Reason}\" is not the message \"{refused.Message}\" without its parameter");
            }
        }
        Assert.True(wrong.Count == 0, "Refusals of the wrong kind or reason:" + Environment.NewLine + string.Join(Environment.NewLine, wrong));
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

    /// <summary>
    /// E4: fractional parts are compared exactly, never rounded. Worked by hand:
    /// <list type="bullet">
    /// <item>Proportional, G = 1 Wh, S01 4,999,999 Wh and S02 5,000,001 Wh, ΣC = 10,000,000 Wh. G × C_i = 4,999,999
    /// and 5,000,001; ÷ 10,000,000 gives f_i 0 and 0, remainders 4,999,999 and 5,000,001 (fractional parts 0.4999999
    /// and 0.5000001, equal to six decimals). Σ f_i = 0, so k = 1 Wh goes to the larger remainder, S02: a'_i = 0, 1;
    /// a_i = 0, 1; t_i = 4,999,999, 5,000,000; S = 0. A comparison rounded to six decimals or fewer sees a tie and gives
    /// the Wh to the lower code, S01.</item>
    /// <item>Fixed, G = 1 Wh, ratios S01 0.499999 and S02 0.500001, each site consuming 10 Wh. e_i = 0.499999 and
    /// 0.500001, f_i 0 and 0, k = 1 Wh to the larger fractional part, S02: a'_i = 0, 1; a_i = 0, 1; t_i = 10, 9;
    /// S = 0. Rounded to three decimals both are 0.500, a tie that S01 would take.</item>
    /// </list>
    /// </summary>
    [Fact]
    public void RemaindersComparedExactly()
    {
        string[] sites = ["S01", "S02"];

        var proportional = HalfHourPipeline.Allocate(1, [new("S01", 4_999_999), new("S02", 5_000_001)],
            new AllocationRule(sites, RemainderMode.LargestRemainder, null, null));
        Assert.Equal(new long[] { 0, 1 }, proportional.Sites.Select(s => s.UncappedWh));
        Assert.Equal(new long[] { 0, 1 }, proportional.Sites.Select(s => s.PpaWh));
        Assert.Equal(new long[] { 4_999_999, 5_000_000 }, proportional.Sites.Select(s => s.TopUpWh));
        Assert.Equal(0, proportional.SurplusWh);

        var ratios = new Dictionary<string, decimal> { ["S01"] = 0.499999m, ["S02"] = 0.500001m };
        var fixedRatio = HalfHourPipeline.Allocate(1, [new("S01", 10), new("S02", 10)],
            new AllocationRule(sites, RemainderMode.LargestRemainder, null, ratios));
        Assert.Equal(new long[] { 0, 1 }, fixedRatio.Sites.Select(s => s.UncappedWh));
        Assert.Equal(new long[] { 0, 1 }, fixedRatio.Sites.Select(s => s.PpaWh));
        Assert.Equal(new long[] { 10, 9 }, fixedRatio.Sites.Select(s => s.TopUpWh));
        Assert.Equal(0, fixedRatio.SurplusWh);
    }
}
