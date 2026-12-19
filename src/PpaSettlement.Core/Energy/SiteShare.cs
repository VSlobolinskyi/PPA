namespace PpaSettlement.Core.Energy;

/// <summary>
/// One site's result for one half-hour (SPEC.md section 4), all whole Wh: its consumption C_i; its share once
/// integerised, before the cap, a'_i (<see cref="UncappedWh"/>); its PPA share a_i = min(a'_i, C_i); and its top-up
/// t_i = C_i − a_i.
/// </summary>
public sealed record SiteShare(string SiteCode, long ConsumptionWh, long UncappedWh, long PpaWh, long TopUpWh);
