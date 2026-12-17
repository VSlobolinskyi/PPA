namespace PpaSettlement.Core.Energy;

/// <summary>One site's month: the sums of its half-hours' consumption, PPA share and top-up (SPEC.md rule E7).</summary>
public sealed record SiteMonthTotal(string SiteCode, long ConsumptionWh, long PpaWh, long TopUpWh);
