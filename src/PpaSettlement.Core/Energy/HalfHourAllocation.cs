namespace PpaSettlement.Core.Energy;

/// <summary>
/// One half-hour split across the contract's sites (SPEC.md section 4): the plant's output G, the surplus
/// S = G − Σ a_i, and each site's share, in the order the sites were given.
/// </summary>
public sealed record HalfHourAllocation(long GenerationWh, long SurplusWh, IReadOnlyList<SiteShare> Sites);
