namespace PpaSettlement.Core.Energy;

/// <summary>One site's consumption C_i in one half-hour, whole Wh (SPEC.md section 4).</summary>
public readonly record struct SiteConsumption(string SiteCode, long ConsumptionWh);
