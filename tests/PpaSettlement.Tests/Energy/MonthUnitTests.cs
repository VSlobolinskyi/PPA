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
    /// half-hour and the site: the settlement command checks completeness first, so this guards its caller. Every
    /// other refusal of a half-hour's readings names its half-hour the same way, the pipeline's own refusal kept
    /// inside it.
    /// </summary>
    [Fact]
    public void MonthNeedsEverySiteEachHalfHour()
    {
        var second = First.AddMinutes(30);
        HalfHourReadings complete = Reading(First, 1000, AllSites(400, 700, 200));

        var missing = Refused([complete, Reading(second, 1000, new("S01", 400), new("S03", 200))]);
        Assert.Contains("The half-hour 2026-11-10T03:30:00Z is refused", missing.Message);
        Assert.Contains("Site S02 has no consumption", missing.Message);

        var twice = Refused(
            [complete, Reading(second, 1000, new("S01", 400), new("S02", 700), new("S02", 700), new("S03", 200))]);
        Assert.Contains("The half-hour 2026-11-10T03:30:00Z is refused", twice.Message);
        Assert.Contains("Site S02 is given twice", twice.Message);

        var other = Refused([Reading(First, 1000, [.. AllSites(400, 700, 200), new("S04", 1)])]);
        Assert.Contains("The half-hour 2026-11-10T03:00:00Z is refused", other.Message);
        Assert.Contains("Site S04 is not one of the contract's sites", other.Message);

        var below = Refused([complete, Reading(second, 1000, AllSites(400, -1, 200))]);
        Assert.Contains("The half-hour 2026-11-10T03:30:00Z is refused", below.Message);
        Assert.Contains("Site S02's consumption is below 0", below.Message);

        var negative = Refused([complete, Reading(second, -5, AllSites(400, 700, 200))]);
        Assert.Contains("The half-hour 2026-11-10T03:30:00Z is refused", negative.Message);
        Assert.IsType<ArgumentOutOfRangeException>(negative.InnerException);

        var beyond = Refused([Reading(First, 1000, AllSites(long.MaxValue, 1, 0))]);
        Assert.Contains("The half-hour 2026-11-10T03:00:00Z is refused", beyond.Message);
        Assert.Contains("sums beyond", beyond.Message);

        var none = Refused([complete, new HalfHourReadings(second, 1000, null!)]);
        Assert.Contains("The half-hour 2026-11-10T03:30:00Z is refused", none.Message);
        Assert.IsType<ArgumentNullException>(none.InnerException);

        static ArgumentException Refused(HalfHourReadings[] halfHours)
        {
            var refused = Assert.Throws<ArgumentException>(() => MonthSettlement.Settle(halfHours, Rule));
            Assert.Equal("halfHours", refused.ParamName);
            Assert.DoesNotContain("(Parameter 'consumption')", refused.Message);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(refused.Message, @"\(Parameter '"));
            Assert.IsAssignableFrom<ArgumentException>(refused.InnerException);
            Assert.IsNotType<InvalidAllocationRuleException>(refused.InnerException);
            return refused;
        }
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

        // The lists cannot be changed through a cast (an array would take the write), so the totals stay the sums of
        // what they hold.
        Assert.Throws<NotSupportedException>(
            () => ((IList<IntervalSettlement>)month.Intervals)[0] = new IntervalSettlement(First, 9, 9));
        Assert.Throws<NotSupportedException>(
            () => ((IList<SiteAllocation>)month.Allocations)[0] = new SiteAllocation(First, "S01", 9, 9, 0));
        Assert.Throws<NotSupportedException>(
            () => ((IList<SiteMonthTotal>)month.SiteTotals)[0] = new SiteMonthTotal("S01", 9, 9, 0));
        var halfHour = HalfHourPipeline.Allocate(1000, AllSites(400, 700, 200), Rule);
        Assert.Throws<NotSupportedException>(
            () => ((IList<SiteShare>)halfHour.Sites)[0] = new SiteShare("S01", 9, 9, 9, 0));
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

        foreach (var kind in new[] { DateTimeKind.Unspecified, DateTimeKind.Local })
        {
            var notUtc = DateTime.SpecifyKind(First, kind);
            var refused = Assert.Throws<ArgumentException>(() => MonthSettlement.Settle(
                [Reading(notUtc, 1000, AllSites(400, 700, 200))], Rule));
            Assert.Contains("is not a UTC instant", refused.Message);
            Assert.Contains($"2026-11-10T03:00:00 ({kind})", refused.Message);
            Assert.DoesNotContain("2026-11-10T03:00:00Z", refused.Message);
        }

        var missing = Assert.Throws<ArgumentException>(() => MonthSettlement.Settle(
            [Reading(First, 1000, AllSites(400, 700, 200)), null!], Rule));
        Assert.Contains("Half-hour number 1 is null", missing.Message);
        Assert.Equal("halfHours", missing.ParamName);
    }
}
