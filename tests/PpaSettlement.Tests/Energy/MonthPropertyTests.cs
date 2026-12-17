using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace PpaSettlement.Tests.Energy;

/// <summary>
/// Rules E6 and E7 of SPEC.md section 4 over generated months: any rule, one half-hour to a whole month of 1,440
/// (<see cref="EnergyGenerators.Months"/>).
/// </summary>
[Trait("Kind", "property")]
public sealed class MonthPropertyTests
{
    /// <summary>
    /// E6, its recorded half: S is kept per half-hour, one interval for each half-hour given, each holding G minus what
    /// its sites received, and the month's surplus is the sum of its intervals' surplus
    /// (<c>SettlementRun.SurplusWh</c> = Σ <c>SettlementInterval.SurplusWh</c>). Its other half, "no invoice line
    /// carries surplus energy", is asserted once invoice lines exist.
    /// </summary>
    [Property]
    public Property SurplusRecordedNotInvoiced() => Prop.ForAll(EnergyGenerators.Months, month =>
    {
        var settlement = month.Settle();
        var received = settlement.Allocations.ToLookup(a => a.IntervalStartUtc);
        return settlement.Intervals.Count == month.HalfHours.Length
            && settlement.Intervals.All(i => i.SurplusWh == i.GenerationWh - received[i.IntervalStartUtc].Sum(a => a.PpaWh))
            && settlement.SurplusWh == settlement.Intervals.Sum(i => i.SurplusWh);
    });

    /// <summary>
    /// E7: for each site and month, Σ PPA Wh + Σ top-up Wh = Σ consumption Wh, the consumption summed from the readings
    /// given; and each site's month totals are the sums of its half-hours.
    /// </summary>
    [Property]
    public Property PpaPlusTopUpEqualsConsumption() => Prop.ForAll(EnergyGenerators.Months, month =>
    {
        var settlement = month.Settle();
        return month.Rule.SiteCodes.All(code =>
        {
            var consumed = month.HalfHours.Sum(h => h.Consumption.Single(c => c.SiteCode == code).ConsumptionWh);
            var allocations = settlement.Allocations.Where(a => a.SiteCode == code).ToList();
            var total = settlement.SiteTotals.Single(t => t.SiteCode == code);
            return allocations.Count == month.HalfHours.Length
                && allocations.Sum(a => a.PpaWh) + allocations.Sum(a => a.TopUpWh) == consumed
                && total.ConsumptionWh == consumed
                && total.PpaWh == allocations.Sum(a => a.PpaWh)
                && total.TopUpWh == allocations.Sum(a => a.TopUpWh)
                && total.PpaWh + total.TopUpWh == total.ConsumptionWh;
        });
    });
}
