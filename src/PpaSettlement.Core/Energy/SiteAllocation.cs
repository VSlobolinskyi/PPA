namespace PpaSettlement.Core.Energy;

/// <summary>
/// One site's share of one half-hour: its consumption, its PPA share a_i and its top-up t_i, the values an
/// <c>Allocation</c> holds (SPEC.md section 2, rule E7).
/// </summary>
public sealed record SiteAllocation(DateTime IntervalStartUtc, string SiteCode, long ConsumptionWh, long PpaWh,
    long TopUpWh);
