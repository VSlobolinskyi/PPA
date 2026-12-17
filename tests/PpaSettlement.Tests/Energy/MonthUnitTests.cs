using PpaSettlement.Core;
using PpaSettlement.Core.Energy;

namespace PpaSettlement.Tests.Energy;

/// <summary>A month built from its half-hours, and its guards on the caller. Every instant is built in UTC.</summary>
[Trait("Kind", "unit")]
public sealed class MonthUnitTests
{
    private static readonly AllocationRule Rule =
        new(["S01", "S02", "S03"], RemainderMode.LargestRemainder, null, null);

    private static readonly DateTime First = new(2026, 11, 10, 3, 0, 0, DateTimeKind.Utc);

    private static HalfHourReadings Reading(DateTime start, long generationWh, params SiteConsumption[] consumption) =>
        new(start, generationWh, consumption);

    private static SiteConsumption[] AllSites(long s01, long s02, long s03) =>
        [new("S01", s01), new("S02", s02), new("S03", s03)];

    /// <summary>
    /// A half-hour missing a site's consumption, or naming a site twice, is refused with an argument error naming the
    /// half-hour and the site: the settlement command checks completeness first, so this guards its caller.
    /// </summary>
    [Fact]
    public void MonthNeedsEverySiteEachHalfHour()
    {
        var second = First.AddMinutes(30);
        HalfHourReadings complete = Reading(First, 1000, AllSites(400, 700, 200));

        var missing = Assert.Throws<ArgumentException>(() => MonthSettlement.Settle(
            [complete, Reading(second, 1000, new("S01", 400), new("S03", 200))], Rule));
        Assert.Contains("2026-11-10T03:30:00Z", missing.Message);
        Assert.Contains("site S02", missing.Message);

        var twice = Assert.Throws<ArgumentException>(() => MonthSettlement.Settle(
            [complete, Reading(second, 1000, new("S01", 400), new("S02", 700), new("S02", 700), new("S03", 200))],
            Rule));
        Assert.Contains("2026-11-10T03:30:00Z", twice.Message);
        Assert.Contains("site S02 twice", twice.Message);

        var other = Assert.Throws<ArgumentException>(() => MonthSettlement.Settle(
            [Reading(First, 1000, [.. AllSites(400, 700, 200), new("S04", 1)])], Rule));
        Assert.Contains("2026-11-10T03:00:00Z", other.Message);
        Assert.Contains("site S04", other.Message);

        Assert.All(new[] { missing, twice, other }, e => Assert.IsNotType<InvalidAllocationRuleException>(e));
    }

    /// <summary>The month's generation is the sum of the half-hours' G, with one interval per half-hour given.</summary>
    [Fact]
    public void MonthTotalsAreSumsOfItsHalfHours()
    {
        HalfHourReadings[] halfHours =
        [
            Reading(First, 1000, AllSites(400, 700, 200)),
            Reading(First.AddMinutes(30), 0, AllSites(400, 700, 200)),
            Reading(First.AddMinutes(60), 1500, AllSites(400, 700, 200)),
        ];

        var month = MonthSettlement.Settle(halfHours, Rule);

        Assert.Equal(2500, month.GenerationWh);
        Assert.Equal(3, month.Intervals.Count);
        Assert.Equal(9, month.Allocations.Count);
        Assert.Equal(halfHours.Select(h => h.IntervalStartUtc), month.Intervals.Select(i => i.IntervalStartUtc));
        Assert.Equal(halfHours.Select(h => h.GenerationWh), month.Intervals.Select(i => i.GenerationWh));
        Assert.Equal(new[] { "S01", "S02", "S03" }, month.SiteTotals.Select(t => t.SiteCode));
        Assert.Equal(0, MonthSettlement.Settle([], Rule).GenerationWh);
        Assert.Empty(MonthSettlement.Settle([], Rule).Intervals);
    }

    /// <summary>
    /// A half-hour given twice, by its UTC start, is refused naming it; so is a start that is not a half-hour in UTC
    /// (rule H1, the time model's own check).
    /// </summary>
    [Fact]
    public void HalfHourGivenTwiceRefused()
    {
        var twice = Assert.Throws<ArgumentException>(() => MonthSettlement.Settle(
            [Reading(First, 1000, AllSites(400, 700, 200)), Reading(First, 900, AllSites(1, 2, 3))], Rule));
        Assert.Contains("2026-11-10T03:00:00Z is given twice", twice.Message);

        var quarter = Assert.Throws<ArgumentException>(() => MonthSettlement.Settle(
            [Reading(First.AddMinutes(15), 1000, AllSites(400, 700, 200))], Rule));
        Assert.Contains("2026-11-10T03:15:00Z", quarter.Message);

        var unspecified = DateTime.SpecifyKind(First, DateTimeKind.Unspecified);
        Assert.Throws<ArgumentException>(() => MonthSettlement.Settle(
            [Reading(unspecified, 1000, AllSites(400, 700, 200))], Rule));
    }
}
