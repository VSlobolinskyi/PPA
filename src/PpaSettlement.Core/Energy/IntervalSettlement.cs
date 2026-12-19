namespace PpaSettlement.Core.Energy;

/// <summary>
/// One half-hour of a month's settlement: its generation and the surplus not allocated to any site, the values a
/// <c>SettlementInterval</c> holds (SPEC.md section 2, rule E6).
/// </summary>
public sealed record IntervalSettlement(DateTime IntervalStartUtc, long GenerationWh, long SurplusWh);
