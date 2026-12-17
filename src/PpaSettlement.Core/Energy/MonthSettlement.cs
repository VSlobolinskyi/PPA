using System.Collections.ObjectModel;
using System.Globalization;
using PpaSettlement.Core.Time;

namespace PpaSettlement.Core.Energy;

/// <summary>
/// A customer's month settled from its half-hours (SPEC.md section 4): one interval per half-hour with its generation
/// and surplus, one allocation per site per half-hour, each site's month totals, and the month's generation and surplus,
/// each the sum of its intervals (rule E6). Intervals and allocations follow the order the half-hours were given; the
/// site totals follow the rule's sites. Only <see cref="Settle"/> makes one, and its lists cannot be changed, so its
/// totals are always the sums of its half-hours.
/// </summary>
public sealed class MonthSettlement
{
    private MonthSettlement(IList<IntervalSettlement> intervals, IList<SiteAllocation> allocations,
        IList<SiteMonthTotal> siteTotals, long generationWh, long surplusWh)
    {
        Intervals = new ReadOnlyCollection<IntervalSettlement>(intervals);
        Allocations = new ReadOnlyCollection<SiteAllocation>(allocations);
        SiteTotals = new ReadOnlyCollection<SiteMonthTotal>(siteTotals);
        GenerationWh = generationWh;
        SurplusWh = surplusWh;
    }

    /// <summary>One per half-hour given, in that order: its generation and surplus (<c>SettlementInterval</c>).</summary>
    public IReadOnlyList<IntervalSettlement> Intervals { get; }

    /// <summary>One per site per half-hour, by half-hour then in the order the sites were given (<c>Allocation</c>).</summary>
    public IReadOnlyList<SiteAllocation> Allocations { get; }

    /// <summary>Each of the rule's sites, in its order: its month's consumption, PPA share and top-up.</summary>
    public IReadOnlyList<SiteMonthTotal> SiteTotals { get; }

    /// <summary>The month's generation, the sum of its intervals' (<c>SettlementRun.GenerationWh</c>).</summary>
    public long GenerationWh { get; }

    /// <summary>The month's surplus, the sum of its intervals' (<c>SettlementRun.SurplusWh</c>, rule E6).</summary>
    public long SurplusWh { get; }

    /// <summary>
    /// Runs the half-hour pipeline on each half-hour under <paramref name="rule"/>, and sums the month. Whether the
    /// half-hours are the whole month (rule H3) is the caller's to check first; this checks each half-hour on its own.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// A half-hour is null; its start is not a UTC instant at minute 0 or 30 (rule H1); it is given twice; or the
    /// pipeline refuses its readings (<see cref="HalfHourPipeline.Allocate"/>: a site missing, named twice or not the
    /// contract's, a value below 0, a total past a long). The message names the half-hour's UTC start; a pipeline
    /// refusal is kept as the inner exception.
    /// </exception>
    /// <exception cref="OverflowException">A month total goes beyond what a long holds.</exception>
    public static MonthSettlement Settle(IReadOnlyList<HalfHourReadings> halfHours, AllocationRule rule)
    {
        ArgumentNullException.ThrowIfNull(halfHours);
        ArgumentNullException.ThrowIfNull(rule);

        var intervals = new List<IntervalSettlement>(halfHours.Count);
        var allocations = new List<SiteAllocation>();
        var totals = rule.SiteCodes.ToDictionary(code => code, _ => new Totals(), StringComparer.Ordinal);
        var starts = new HashSet<DateTime>();
        long generation = 0, surplus = 0;
        for (var index = 0; index < halfHours.Count; index++)
        {
            var halfHour = halfHours[index]
                ?? throw new ArgumentException($"Half-hour number {index} is null.", nameof(halfHours));
            var start = halfHour.IntervalStartUtc;
            if (!HalfHour.IsAligned(start))
            {
                throw new ArgumentException($"The half-hour {AsGiven(start)} is not a UTC instant at minute 0 or 30.",
                    nameof(halfHours));
            }
            if (!starts.Add(start))
            {
                throw new ArgumentException($"The half-hour {Name(start)} is given twice.", nameof(halfHours));
            }

            HalfHourAllocation result;
            try
            {
                result = HalfHourPipeline.Allocate(halfHour.GenerationWh, halfHour.Consumption, rule);
            }
            catch (ArgumentException refused)
            {
                throw new ArgumentException($"The half-hour {Name(start)} is refused: {WithoutParameter(refused)}",
                    nameof(halfHours), refused);
            }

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
            .ToArray();
        return new MonthSettlement(intervals.ToArray(), allocations.ToArray(), siteTotals, generation, surplus);
    }

    /// <summary>A start as given: a UTC value as <see cref="Name"/>; any other kind without a Z, and with its kind.</summary>
    private static string AsGiven(DateTime start) => start.Kind == DateTimeKind.Utc
        ? Name(start)
        : start.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + $" ({start.Kind})";

    /// <summary>An argument error's message without its " (Parameter 'x')" text: the parameter is not Settle's.</summary>
    private static string WithoutParameter(ArgumentException refused)
    {
        return refused.ParamName is null
            ? refused.Message
            : refused.Message.Replace($" (Parameter '{refused.ParamName}')", "", StringComparison.Ordinal);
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
