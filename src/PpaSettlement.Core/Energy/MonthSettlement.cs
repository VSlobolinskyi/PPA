using System.Globalization;
using PpaSettlement.Core.Time;

namespace PpaSettlement.Core.Energy;

/// <summary>
/// A customer's month settled from its half-hours (SPEC.md section 4): one interval per half-hour with its generation
/// and surplus, one allocation per site per half-hour, each site's month totals, and the month's generation and surplus,
/// each the sum of its intervals (rule E6). Intervals and allocations follow the order the half-hours were given; the
/// site totals follow the rule's sites.
/// </summary>
public sealed record MonthSettlement(
    IReadOnlyList<IntervalSettlement> Intervals,
    IReadOnlyList<SiteAllocation> Allocations,
    IReadOnlyList<SiteMonthTotal> SiteTotals,
    long GenerationWh,
    long SurplusWh)
{
    /// <summary>
    /// Runs the half-hour pipeline on each half-hour under <paramref name="rule"/>, and sums the month. Whether the
    /// half-hours are the whole month (rule H3) is the caller's to check first; this checks each half-hour on its own.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// A half-hour's start is not a UTC instant at minute 0 or 30 (rule H1), a half-hour is given twice, or a half-hour
    /// misses one of the rule's sites, names a site twice or names another site; the message names the half-hour and
    /// the site. The pipeline's own refusals pass through (<see cref="HalfHourPipeline.Allocate"/>).
    /// </exception>
    /// <exception cref="OverflowException">A month total goes beyond what a long holds.</exception>
    public static MonthSettlement Settle(IReadOnlyList<HalfHourReadings> halfHours, AllocationRule rule)
    {
        ArgumentNullException.ThrowIfNull(halfHours);
        ArgumentNullException.ThrowIfNull(rule);

        var intervals = new List<IntervalSettlement>(halfHours.Count);
        var allocations = new List<SiteAllocation>(halfHours.Count * rule.SiteCodes.Count);
        var totals = rule.SiteCodes.ToDictionary(code => code, _ => new Totals(), StringComparer.Ordinal);
        var starts = new HashSet<DateTime>();
        long generation = 0, surplus = 0;
        foreach (var halfHour in halfHours)
        {
            ArgumentNullException.ThrowIfNull(halfHour, nameof(halfHours));
            var start = halfHour.IntervalStartUtc;
            if (!HalfHour.IsAligned(start))
            {
                throw new ArgumentException($"The half-hour {Name(start)} is not a UTC instant at minute 0 or 30.",
                    nameof(halfHours));
            }
            if (!starts.Add(start))
            {
                throw new ArgumentException($"The half-hour {Name(start)} is given twice.", nameof(halfHours));
            }
            CheckSites(halfHour, rule);

            var result = HalfHourPipeline.Allocate(halfHour.GenerationWh, halfHour.Consumption, rule);
            intervals.Add(new IntervalSettlement(start, result.GenerationWh, result.SurplusWh));
            generation = checked(generation + result.GenerationWh);
            surplus = checked(surplus + result.SurplusWh);
            foreach (var site in result.Sites)
            {
                allocations.Add(new SiteAllocation(start, site.SiteCode, site.ConsumptionWh, site.PpaWh, site.TopUpWh));
                var total = totals[site.SiteCode];
                total.ConsumptionWh = checked(total.ConsumptionWh + site.ConsumptionWh);
                total.PpaWh = checked(total.PpaWh + site.PpaWh);
                total.TopUpWh = checked(total.TopUpWh + site.TopUpWh);
            }
        }

        var siteTotals = rule.SiteCodes
            .Select(code => new SiteMonthTotal(code, totals[code].ConsumptionWh, totals[code].PpaWh, totals[code].TopUpWh))
            .ToList();
        return new MonthSettlement(intervals, allocations, siteTotals, generation, surplus);
    }

    /// <summary>Each of the rule's sites once in the half-hour, and no other, named with the half-hour if not.</summary>
    private static void CheckSites(HalfHourReadings halfHour, AllocationRule rule)
    {
        ArgumentNullException.ThrowIfNull(halfHour.Consumption, nameof(halfHour));
        var start = Name(halfHour.IntervalStartUtc);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var site in halfHour.Consumption)
        {
            if (site.SiteCode is null || !rule.HasSite(site.SiteCode))
            {
                throw new ArgumentException(
                    $"The half-hour {start} names site {site.SiteCode}, which is not one of the contract's sites.",
                    "halfHours");
            }
            if (!seen.Add(site.SiteCode))
            {
                throw new ArgumentException($"The half-hour {start} names site {site.SiteCode} twice.", "halfHours");
            }
        }
        var missing = rule.SiteCodes.FirstOrDefault(code => !seen.Contains(code));
        if (missing is not null)
        {
            throw new ArgumentException($"The half-hour {start} has no consumption for site {missing}.", "halfHours");
        }
    }

    private static string Name(DateTime start) =>
        start.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>One site's running sums while the month is added up.</summary>
    private sealed class Totals
    {
        public long ConsumptionWh { get; set; }

        public long PpaWh { get; set; }

        public long TopUpWh { get; set; }
    }
}
