namespace PpaSettlement.Core.Energy;

/// <summary>One half-hour's readings: its start in UTC (SPEC.md rule H1), the plant's output G and each site's C_i.</summary>
public sealed record HalfHourReadings(DateTime IntervalStartUtc, long GenerationWh,
    IReadOnlyList<SiteConsumption> Consumption);
