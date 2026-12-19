using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using PpaSettlement.Core;
using PpaSettlement.Core.Money;
using PpaSettlement.Tests.Money;

namespace PpaSettlement.Tests.Energy;

/// <summary>
/// Rules E6 and E7 of SPEC.md section 4 over generated months: any rule, one half-hour to a whole month of 1,440
/// (<see cref="EnergyGenerators.Months"/>).
/// </summary>
[Trait("Kind", "property")]
public sealed class MonthPropertyTests
{
    /// <summary>
    /// E6, both halves. Recorded: S is kept per half-hour, one interval for each half-hour given, each holding G minus
    /// what its sites received, and the month's surplus is the sum of its intervals' surplus
    /// (<c>SettlementRun.SurplusWh</c> = Σ <c>SettlementInterval.SurplusWh</c>). Not invoiced: the month's site totals,
    /// priced at the generated prices and rate, give lines whose PPA and top-up energy sum to each site's consumption,
    /// and whose PPA energy sums over the invoice to the month's generation minus its surplus, so no invoice line
    /// carries surplus energy.
    /// </summary>
    [Property]
    public Property SurplusRecordedNotInvoiced() => Prop.ForAll(MoneyGenerators.PricedMonths, c =>
    {
        var settlement = c.Month.Settle();
        var received = settlement.Allocations.ToLookup(a => a.IntervalStartUtc);
        var recorded = settlement.Intervals.Count == c.Month.HalfHours.Length
            && settlement.Intervals.All(i => i.SurplusWh == i.GenerationWh - received[i.IntervalStartUtc].Sum(a => a.PpaWh))
            && settlement.SurplusWh == settlement.Intervals.Sum(i => i.SurplusWh);

        var invoice = InvoicePricing.Price(
            InvoicePricing.LinesFor(settlement.SiteTotals, c.PpaPrice, c.TopUpPrice, c.Rate));
        var notInvoiced = settlement.SiteTotals.All(site =>
                invoice.Lines.Where(l => l.SiteCode == site.SiteCode).Sum(l => l.EnergyWh) == site.ConsumptionWh)
            && invoice.Lines.Where(l => l.Kind == LineKind.Ppa).Sum(l => l.EnergyWh)
                == settlement.GenerationWh - settlement.SurplusWh;

        return recorded && notInvoiced;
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
